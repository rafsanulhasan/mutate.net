from decimal import Decimal
from uuid import uuid4

import pytest
from bank_fixture import BankFixture

from bank.application.transfers.service import TransferRequest
from bank.domain.accounts import Account


def open_accounts(
    seeded: BankFixture,
    from_currency: str = "EUR",
    to_currency: str = "EUR",
    balance: Decimal = Decimal(1000),
    country: str = "NL",
    income: Decimal = Decimal(4000),
) -> tuple[Account, Account]:
    customer = seeded.new_customer(country=country, income=income)
    accounts = seeded.bank.account_service
    source = accounts.open(customer.id, "CUR", from_currency).value
    target = accounts.open(customer.id, "CUR", to_currency).value
    if balance > 0:
        accounts.deposit(source.id, balance, "funding")
    return source, target


def test_a_transfer_moves_the_amount(seeded: BankFixture) -> None:
    source, target = open_accounts(seeded)
    receipt = seeded.bank.transfer_service.transfer(TransferRequest(source.id, target.id, Decimal(300), "rent"))
    assert receipt.is_success
    assert source.balance == 700
    assert target.balance == 300
    assert receipt.value.fee == 0
    assert receipt.value.rate == 1


def test_instant_transfers_cost_a_fee(seeded: BankFixture) -> None:
    source, target = open_accounts(seeded)
    request = TransferRequest(source.id, target.id, Decimal(100), "now", instant=True)
    receipt = seeded.bank.transfer_service.transfer(request)
    assert receipt.value.fee == Decimal("0.50")
    assert source.balance == Decimal("899.50")


@pytest.mark.parametrize(
    ("from_currency", "to_currency", "amount", "credited", "fee"),
    [
        ("EUR", "USD", Decimal(1000), Decimal("1086.96"), Decimal("2.50")),
        ("GBP", "EUR", Decimal(200), Decimal("234.00"), Decimal("2.00")),
        ("EUR", "JPY", Decimal(100), Decimal(16393), Decimal("2.00")),
    ],
)
def test_cross_currency_transfers_convert_and_charge(
    seeded: BankFixture, from_currency: str, to_currency: str, amount: Decimal, credited: Decimal, fee: Decimal
) -> None:
    source, target = open_accounts(seeded, from_currency, to_currency, balance=Decimal(5000))
    receipt = seeded.bank.transfer_service.transfer(TransferRequest(source.id, target.id, amount, "fx"))
    assert receipt.is_success, receipt.errors
    assert target.balance == credited
    assert receipt.value.fee == fee


@pytest.mark.parametrize("reference", ["", "   "])
def test_a_reference_is_required(seeded: BankFixture, reference: str) -> None:
    source, target = open_accounts(seeded, balance=Decimal(0))
    request = TransferRequest(source.id, target.id, Decimal(1), reference)
    assert seeded.bank.transfer_service.transfer(request).has_error("reference.invalid")


def test_same_account_unknown_account_and_insufficient_funds_are_refused(seeded: BankFixture) -> None:
    source, target = open_accounts(seeded, balance=Decimal(50))
    transfer = seeded.bank.transfer_service.transfer
    assert transfer(TransferRequest(source.id, source.id, Decimal(1), "x")).has_error("transfer.sameAccount")
    assert transfer(TransferRequest(source.id, uuid4(), Decimal(1), "x")).has_error("account.notFound")
    assert transfer(TransferRequest(source.id, target.id, Decimal("50.01"), "x")).has_error("funds.insufficient")
    assert transfer(TransferRequest(source.id, target.id, Decimal(0), "x")).has_error("amount.positive")


def test_an_amount_that_converts_to_nothing_is_refused(seeded: BankFixture) -> None:
    source, target = open_accounts(seeded, "JPY", "EUR", balance=Decimal(100))
    request = TransferRequest(source.id, target.id, Decimal("0.50"), "fx")
    assert seeded.bank.transfer_service.transfer(request).has_error("amount.tooSmall")
    assert source.balance == 100


def test_large_transfers_of_high_risk_customers_need_review(seeded: BankFixture) -> None:
    source, target = open_accounts(seeded, balance=Decimal(20_000), country="PT", income=Decimal(0))
    transfer = seeded.bank.transfer_service.transfer
    assert transfer(TransferRequest(source.id, target.id, Decimal(15_000), "big")).has_error("transfer.review")
    assert transfer(TransferRequest(source.id, target.id, Decimal(14_999), "big")).is_success


def test_a_batch_runs_instant_transfers_first_and_smallest_first(seeded: BankFixture) -> None:
    source, target = open_accounts(seeded, balance=Decimal(100))
    results = seeded.bank.transfer_service.batch(
        [
            TransferRequest(source.id, target.id, Decimal(60), "a"),
            TransferRequest(source.id, target.id, Decimal(30), "b", instant=True),
            TransferRequest(source.id, target.id, Decimal(50), "c"),
        ]
    )
    assert [r.is_success for r in results] == [True, True, False]
    assert source.balance == Decimal("19.50")
