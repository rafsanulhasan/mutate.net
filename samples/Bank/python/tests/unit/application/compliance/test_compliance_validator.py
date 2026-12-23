from decimal import Decimal
from uuid import uuid4

import pytest

from bank.application.compliance.validator import ComplianceValidator
from bank.application.validation import NIL_ID, ProductRequest


@pytest.fixture
def validator() -> ComplianceValidator:
    return ComplianceValidator()


def test_a_complete_request_is_valid(validator: ComplianceValidator) -> None:
    assert validator.validate(ProductRequest(uuid4(), Decimal(500), 0, "EUR")) == []


@pytest.mark.parametrize(
    ("amount", "term", "currency", "code"),
    [
        (Decimal("0"), 0, "EUR", "amount.positive"),
        (Decimal("10000001"), 0, "EUR", "amount.max"),
        (Decimal("100"), 1, "EUR", "term.range"),
        (Decimal("100"), 0, "XYZ", "currency.unsupported"),
    ],
)
def test_a_broken_rule_is_reported_by_code(
    validator: ComplianceValidator, amount: Decimal, term: int, currency: str, code: str
) -> None:
    errors = validator.validate(ProductRequest(uuid4(), amount, term, currency))
    assert [e.code for e in errors] == [code]


def test_missing_customer_and_long_purpose_are_both_reported(validator: ComplianceValidator) -> None:
    errors = validator.validate(ProductRequest(NIL_ID, Decimal(500), 0, "EUR", "x" * 201))
    assert [e.code for e in errors] == ["customer.required", "purpose.length"]
