from decimal import Decimal
from uuid import uuid4

import pytest

from bank.application.foreign_exchange.validator import ForeignExchangeValidator
from bank.application.validation import NIL_ID, ProductRequest


@pytest.fixture
def validator() -> ForeignExchangeValidator:
    return ForeignExchangeValidator()


def test_a_complete_request_is_valid(validator: ForeignExchangeValidator) -> None:
    assert validator.validate(ProductRequest(uuid4(), Decimal(500), 0, "EUR")) == []


@pytest.mark.parametrize(
    ("amount", "term", "currency", "code"),
    [
        (Decimal("0"), 0, "EUR", "amount.positive"),
        (Decimal("1000001"), 0, "EUR", "amount.max"),
        (Decimal("100"), 1, "EUR", "term.range"),
        (Decimal("100"), 0, "XYZ", "currency.unsupported"),
    ],
)
def test_a_broken_rule_is_reported_by_code(
    validator: ForeignExchangeValidator, amount: Decimal, term: int, currency: str, code: str
) -> None:
    errors = validator.validate(ProductRequest(uuid4(), amount, term, currency))
    assert [e.code for e in errors] == [code]


def test_missing_customer_and_long_purpose_are_both_reported(validator: ForeignExchangeValidator) -> None:
    errors = validator.validate(ProductRequest(NIL_ID, Decimal(500), 0, "EUR", "x" * 201))
    assert [e.code for e in errors] == ["customer.required", "purpose.length"]
