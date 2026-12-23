from decimal import Decimal
from uuid import uuid4

import pytest

from bank.application.personal_loan.validator import PersonalLoanValidator
from bank.application.validation import NIL_ID, ProductRequest


@pytest.fixture
def validator() -> PersonalLoanValidator:
    return PersonalLoanValidator()


def test_a_complete_request_is_valid(validator: PersonalLoanValidator) -> None:
    assert validator.validate(ProductRequest(uuid4(), Decimal(2000), 36, "EUR")) == []


@pytest.mark.parametrize(
    ("amount", "term", "currency", "code"),
    [
        (Decimal("0"), 36, "EUR", "amount.positive"),
        (Decimal("75001"), 36, "EUR", "amount.max"),
        (Decimal("100"), 97, "EUR", "term.range"),
        (Decimal("100"), 36, "XYZ", "currency.unsupported"),
    ],
)
def test_a_broken_rule_is_reported_by_code(
    validator: PersonalLoanValidator, amount: Decimal, term: int, currency: str, code: str
) -> None:
    errors = validator.validate(ProductRequest(uuid4(), amount, term, currency))
    assert [e.code for e in errors] == [code]


def test_missing_customer_and_long_purpose_are_both_reported(validator: PersonalLoanValidator) -> None:
    errors = validator.validate(ProductRequest(NIL_ID, Decimal(2000), 36, "EUR", "x" * 201))
    assert [e.code for e in errors] == ["customer.required", "purpose.length"]
