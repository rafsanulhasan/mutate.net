"""What the scoring products and the lenders refuse once they know the customer."""

from decimal import Decimal

import pytest
from bank_fixture import BankFixture
from desks import desk_for

from bank.application.abstractions import ProductContract
from bank.application.validation import ProductRequest
from bank.domain.customers import Customer
from bank.domain.results import Error, Result


def open_product(
    empty: BankFixture, code: str, customer: Customer, amount: int, term: int = 0
) -> Result[ProductContract]:
    return desk_for(code, empty.bank).service.open(ProductRequest(customer.id, Decimal(amount), term, "EUR"))


@pytest.mark.parametrize(
    ("code", "amount"),
    [
        ("PAY8", 10_001),
        ("FRA5", 5001),
        ("FOR15", 20_001),
        ("COM10", 15_001),
    ],
)
def test_a_large_amount_from_a_new_customer_abroad_is_blocked(empty: BankFixture, code: str, amount: int) -> None:
    opened = open_product(empty, code, empty.new_customer(country="BE"), amount)
    assert opened.errors == (Error("risk.blocked", "Blocked with a score of 80."),)


@pytest.mark.parametrize(
    ("code", "amount"),
    [
        ("PAY8", 2501),
        ("FRA5", 1001),
        ("FOR15", 5001),
        ("COM10", 3001),
    ],
)
def test_a_medium_amount_from_a_new_customer_is_reviewed_unless_the_product_allows_more(
    empty: BankFixture, code: str, amount: int
) -> None:
    opened = open_product(empty, code, empty.new_customer(), amount)
    assert opened.has_error("review.required") is (code != "FOR15")


@pytest.mark.parametrize(
    ("code", "term", "expected"),
    [
        ("MOR8", 60, "A payment of 217.76 is too high for the income."),
        ("PER12", 60, "A payment of 234.23 is too high for the income."),
        ("CAR7", 60, "A payment of 229.21 is too high for the income."),
        ("CRE10", 36, "A payment of 415.40 is too high for the income."),
    ],
)
def test_a_loan_must_fit_the_income(empty: BankFixture, code: str, term: int, expected: str) -> None:
    opened = open_product(empty, code, empty.new_customer(income=Decimal(400)), 12_000, term)
    assert opened.errors == (Error("loan.unaffordable", expected),)
