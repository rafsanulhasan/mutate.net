"""Every product from the first request to month end.

Through validator, policy, calculator, service, mapper, ledger and notifications together. The unit tests check each
part on its own and leave mutants alive that only show when the parts meet: a message nobody reads, a limit that is
off by one, a fee that never reaches the ledger.
"""

from collections.abc import Sequence
from dataclasses import replace
from datetime import date, timedelta
from decimal import Decimal
from uuid import uuid4

import pytest
from bank_fixture import BankFixture
from desks import desk_for

from bank.application.abstractions import ProductContract
from bank.application.validation import NIL_ID, ProductRequest
from bank.composition import PRODUCT_CODES
from bank.domain.accounts import LedgerEntry
from bank.domain.customers import Customer, ProductTier, RiskRating, Segment
from bank.domain.results import Error

JUNE = date(2026, 6, 30)
JULY_2028 = date(2028, 7, 31)


def term_of(code: str) -> int:
    match code:
        case "TER11" | "PER12" | "CAR7" | "CRE10":
            return 36
        case "MOR8":
            return 66
        case _:
            return 0


def open_contract(empty: BankFixture, code: str, customer: Customer, amount: int) -> ProductContract:
    request = ProductRequest(customer.id, Decimal(amount), term_of(code), "EUR")
    opened = desk_for(code, empty.bank).service.open(request)
    assert opened.is_success, opened.errors
    return opened.value


def entries_of(empty: BankFixture, contract: ProductContract) -> Sequence[LedgerEntry]:
    return empty.bank.ledger.for_account(contract.account_id)


def statement_of(empty: BankFixture, contract: ProductContract) -> list[str]:
    return sorted(f"{e.description} {e.signed_amount:.2f}" for e in entries_of(empty, contract))


@pytest.mark.parametrize(
    ("code", "max_amount", "min_term", "max_term"),
    [
        ("SAV7", 1_000_000, 0, 0),
        ("CHE8", 250_000, 0, 0),
        ("TER11", 2_000_000, 3, 120),
        ("REW7", 100_000, 0, 0),
        ("MOR8", 1_500_000, 60, 360),
        ("PER12", 75_000, 6, 96),
        ("CAR7", 120_000, 12, 84),
        ("CRE10", 25_000, 1, 36),
        ("PAY8", 500_000, 0, 0),
        ("FRA5", 10_000_000, 0, 0),
        ("FOR15", 1_000_000, 0, 0),
        ("COM10", 10_000_000, 0, 0),
    ],
)
def test_a_request_over_the_limits_is_told_every_reason(
    empty: BankFixture, code: str, max_amount: int, min_term: int, max_term: int
) -> None:
    service = desk_for(code, empty.bank).service
    over = service.open(ProductRequest(NIL_ID, max_amount + Decimal("0.01"), max_term + 1, "XYZ", "x" * 201))
    assert [f"{e.code}: {e.message}" for e in over.errors] == [
        "customer.required: A customer is required.",
        f"amount.max: The amount may not exceed {max_amount}.",
        f"term.range: The term must be {min_term} to {max_term} months.",
        "currency.unsupported: The currency is not supported.",
        "purpose.length: The purpose is too long.",
    ]
    under = service.open(ProductRequest(uuid4(), Decimal(0), min_term - 1, "EUR"))
    assert [e.message for e in under.errors] == [
        "The amount must be positive.",
        f"The term must be {min_term} to {max_term} months.",
    ]

    # The limits themselves are allowed; what is wrong here is only the customer.
    for term in (min_term, max_term):
        at_limit = service.open(ProductRequest(uuid4(), Decimal(max_amount), term, "EUR", "x" * 200))
        assert [f"{e.code}: {e.message}" for e in at_limit.errors] == ["customer.notFound: customer was not found."]


@pytest.mark.parametrize("code", PRODUCT_CODES)
def test_customers_the_product_is_not_for_are_told_why(empty: BankFixture, code: str) -> None:
    service = desk_for(code, empty.bank).service
    abroad = empty.new_customer(country="PT")
    request = ProductRequest(abroad.id, Decimal(1000), term_of(code), "EUR")
    assert service.open(request).errors == (Error("customer.notEligible", "The customer may not hold this product."),)

    high_risk = empty.new_customer(segment=Segment.BUSINESS, income=Decimal(60_000))
    assert high_risk.risk == RiskRating.HIGH
    request = replace(request, customer_id=high_risk.id)
    assert service.open(request).errors == (Error("review.required", "The request needs a manual review."),)
    assert service.portfolio() == 0


@pytest.mark.parametrize(
    ("code", "expected"),
    [
        ("SAV7", "10,000.00 | 2.03 % | silver | open-ended | active"),
        ("CHE8", "10,000.00 | 0.28 % | silver | open-ended | active"),
        ("TER11", "10,000.00 | 3.13 % | silver | 3 years | active"),
        ("REW7", "10,000.00 | 0.98 % | silver | open-ended | active"),
        ("MOR8", "10,000.00 | 3.40 % | silver | 5 years 6 months | active"),
        ("PER12", "10,000.00 | 6.40 % | silver | 3 years | active"),
        ("CAR7", "10,000.00 | 5.00 % | silver | 3 years | active"),
        ("CRE10", "10,000.00 | 14.90 % | silver | 3 years | active"),
    ],
)
def test_a_contract_is_shown_and_announced(empty: BankFixture, code: str, expected: str) -> None:
    customer = empty.new_customer(income=Decimal(9000))
    contract = open_contract(empty, code, customer, 10_000)
    reference = f"{code}-{str(contract.id)[:8].upper()}"
    assert desk_for(code, empty.bank).show([contract], contract.starts_on) == [f"{reference} | {expected}"]

    (sent,) = empty.bank.notifications.sent
    rate = expected.split(" | ")[1]
    assert sent.values == {"amount": "10000.00", "rate": rate, "tier": "Silver"}


@pytest.mark.parametrize("code", PRODUCT_CODES)
def test_the_portfolio_adds_up_contracts_and_tiers(empty: BankFixture, code: str) -> None:
    retail = empty.new_customer(income=Decimal(9000))
    premier = empty.new_customer(segment=Segment.PREMIER, income=Decimal(9000))
    small = open_contract(empty, code, retail, 600)
    other = open_contract(empty, code, retail, 700)
    silver = open_contract(empty, code, premier, 800)
    desk = desk_for(code, empty.bank)
    assert desk.service.portfolio() == 2100
    assert list(desk.service.tier_mix().items()) == [(ProductTier.BRONZE, 2), (ProductTier.SILVER, 1)]
    shown = desk.show([small, silver, other], small.starts_on)
    assert [v.split(" | ")[1] for v in shown] == ["800.00", "700.00", "600.00"]
    assert desk.show([small], small.starts_on - timedelta(days=1))[0].endswith("pending")


@pytest.mark.parametrize("code", PRODUCT_CODES)
def test_month_end_passes_over_frozen_accounts(empty: BankFixture, code: str) -> None:
    customer = empty.new_customer(income=Decimal(9000))
    frozen = open_contract(empty, code, customer, 1000)
    active = open_contract(empty, code, customer, 1000)
    frozen_account = empty.bank.accounts.get(frozen.account_id)
    active_account = empty.bank.accounts.get(active.account_id)
    assert frozen_account is not None
    assert active_account is not None
    frozen_account.freeze()
    before = len(statement_of(empty, frozen))

    result = desk_for(code, empty.bank).service.apply_month_end(JUNE)

    assert (result.product, result.contracts) == (code, 1)
    assert len(statement_of(empty, frozen)) == before
    assert active_account.balance == sum(e.signed_amount for e in entries_of(empty, active))


@pytest.mark.parametrize(
    ("code", "bookings", "totals"),
    [
        (
            "SAV7",
            [
                "Cash -400.00",
                "Monthly fee -4.00",
                "Monthly fee -4.00",
                "Monthly interest 0.75",
                "Monthly interest 0.87",
                "Opening deposit 1000.00",
            ],
            ["0.75/4.00", "0.87/4.00"],
        ),
        (
            "CHE8",
            ["Cash -400.00", "Monthly interest 0.05", "Monthly interest 0.18", "Opening deposit 1000.00"],
            ["0.05/0.00", "0.18/0.00"],
        ),
        (
            "TER11",
            [
                "Cash -400.00",
                "Monthly fee -5.00",
                "Monthly fee -5.00",
                "Monthly interest 1.25",
                "Monthly interest 1.37",
                "Opening deposit 1000.00",
            ],
            ["1.25/5.00", "1.37/5.00"],
        ),
        (
            "REW7",
            ["Cash -400.00", "Monthly interest 0.25", "Monthly interest 0.38", "Opening deposit 1000.00"],
            ["0.25/0.00", "0.38/0.00"],
        ),
        (
            "MOR8",
            [
                "Instalment received 16.86",
                "Instalment received 16.86",
                "Loan disbursement -1000.00",
                "Loan interest -3.21",
                "Loan interest -3.25",
            ],
            ["16.86/3.25", "16.86/3.21"],
        ),
        (
            "PER12",
            [
                "Instalment received 30.83",
                "Instalment received 30.83",
                "Loan disbursement -1000.00",
                "Loan interest -5.61",
                "Loan interest -5.75",
            ],
            ["30.83/5.75", "30.83/5.61"],
        ),
        (
            "CAR7",
            [
                "Instalment received 30.20",
                "Instalment received 30.20",
                "Loan disbursement -1000.00",
                "Loan interest -4.47",
                "Loan interest -4.58",
            ],
            ["30.20/4.58", "30.20/4.47"],
        ),
        (
            "CRE10",
            [
                "Instalment received 34.86",
                "Instalment received 34.86",
                "Loan disbursement -1000.00",
                "Loan interest -12.55",
                "Loan interest -12.83",
            ],
            ["34.86/12.83", "34.86/12.55"],
        ),
        (
            "PAY8",
            [
                "Cash -400.00",
                "Funding 1000.00",
                "Monthly service charge -0.60",
                "Monthly service charge -0.60",
                "Set-up charge -1.50",
            ],
            ["0.00/0.60", "0.00/0.60"],
        ),
        ("FRA5", ["Cash -400.00", "Funding 1000.00"], ["0.00/0.00", "0.00/0.00"]),
        (
            "FOR15",
            [
                "Cash -400.00",
                "Funding 1000.00",
                "Monthly service charge -1.60",
                "Monthly service charge -1.60",
                "Set-up charge -4.00",
            ],
            ["0.00/1.60", "0.00/1.60"],
        ),
        (
            "COM10",
            [
                "Cash -400.00",
                "Funding 1000.00",
                "Monthly service charge -0.40",
                "Monthly service charge -0.40",
                "Set-up charge -1.00",
            ],
            ["0.00/0.40", "0.00/0.40"],
        ),
    ],
)
def test_the_ledger_tells_the_whole_story(
    empty: BankFixture, code: str, bookings: list[str], totals: list[str]
) -> None:
    customer = empty.new_customer(income=Decimal(9000))
    contract = open_contract(empty, code, customer, 1000)
    empty.bank.account_service.withdraw(contract.account_id, Decimal(400), "Cash")
    service = desk_for(code, empty.bank).service
    results = [service.apply_month_end(JUNE), service.apply_month_end(JULY_2028)]

    assert statement_of(empty, contract) == bookings
    assert [f"{r.credited:.2f}/{r.charged:.2f}" for r in results] == totals
