from decimal import Decimal

import pytest

from bank.application.credit_card.calculator import CreditCardCalculator
from bank.domain.customers import RiskRating

calculator = CreditCardCalculator()


@pytest.mark.parametrize(
    ("risk", "months", "expected"),
    [
        (RiskRating.LOW, 12, Decimal("0.1490")),
        (RiskRating.MEDIUM, 25, Decimal("0.1690")),
        (RiskRating.HIGH, 24, Decimal("0.1890")),
        (RiskRating.PROHIBITED, 36, Decimal("0.2340")),
    ],
)
def test_apr_adds_risk_and_long_term_margins_within_bounds(risk: RiskRating, months: int, expected: Decimal) -> None:
    assert calculator.apr(risk, months) == expected


@pytest.mark.parametrize(
    ("principal", "months", "rate", "expected"),
    [
        (Decimal("10000"), 12, Decimal("0.05"), Decimal("856.07")),
        (Decimal("250000"), 240, Decimal("0.04"), Decimal("1514.95")),
        (Decimal("5000"), 36, Decimal("0.12"), Decimal("166.07")),
    ],
)
def test_monthly_payment_amortizes_the_principal(
    principal: Decimal, months: int, rate: Decimal, expected: Decimal
) -> None:
    payment = calculator.monthly_payment(principal, months, rate)
    assert expected - Decimal("0.02") <= payment <= expected + Decimal("0.02")


def test_zero_rate_splits_the_principal_evenly() -> None:
    assert calculator.monthly_payment(Decimal(1200), 12, Decimal(0)) == 100


def test_nothing_to_pay_without_principal_or_term() -> None:
    assert calculator.monthly_payment(Decimal(0), 12, Decimal("0.05")) == 0
    assert calculator.monthly_payment(Decimal(1000), 0, Decimal("0.05")) == 0


@pytest.mark.parametrize(
    ("payment", "income", "expected"),
    [(Decimal("100"), Decimal("4000"), True), (Decimal("400.01"), Decimal("4000"), False)],
)
def test_affordability_compares_the_payment_with_income(payment: Decimal, income: Decimal, expected: bool) -> None:
    assert calculator.is_affordable(payment, income) is expected


def test_schedule_pays_off_the_loan() -> None:
    lines = calculator.schedule(Decimal(6000), 24, Decimal("0.06"))
    assert len(lines) == 24
    assert lines[-1].remaining == 0
    assert lines[0].interest == 30
    assert sum(line.principal for line in lines) == 6000
