from decimal import Decimal

import pytest

from bank.application.term_deposit.calculator import TermDepositCalculator

calculator = TermDepositCalculator()


@pytest.mark.parametrize(
    ("balance", "tenure", "expected"),
    [
        (Decimal("9999"), 0, Decimal("0.0250")),
        (Decimal("10000"), 12, Decimal("0.0275")),
        (Decimal("100000"), 30, Decimal("0.0325")),
        (Decimal("200000"), 36, Decimal("0.0325")),
    ],
)
def test_annual_rate_follows_the_balance_tiers(balance: Decimal, tenure: int, expected: Decimal) -> None:
    assert calculator.annual_rate(balance, tenure) == expected


@pytest.mark.parametrize(
    ("balance", "tenure", "expected"),
    [
        (Decimal("0"), 0, Decimal("0")),
        (Decimal("10500"), 0, Decimal("24.06")),
        (Decimal("101000"), 30, Decimal("273.54")),
    ],
)
def test_monthly_interest_is_rounded_to_cents(balance: Decimal, tenure: int, expected: Decimal) -> None:
    assert calculator.monthly_interest(balance, tenure) == expected


@pytest.mark.parametrize(
    ("balance", "transactions", "expected"),
    [(Decimal("-1"), 3, Decimal("15.00")), (Decimal("0"), 0, Decimal("0.00")), (Decimal("10"), 1000, Decimal("50.00"))],
)
def test_fee_charges_low_balances_and_extra_transactions_up_to_the_cap(
    balance: Decimal, transactions: int, expected: Decimal
) -> None:
    assert calculator.fee(balance, transactions) == expected


def test_projection_compounds_interest_less_fees() -> None:
    assert calculator.project(Decimal(10_000), 12, 0) == Decimal("10278.49")


def test_interest_schedule_has_a_line_per_month() -> None:
    schedule = calculator.interest_schedule(Decimal(100_000), 3, 23)
    assert len(schedule) == 3
    assert schedule[0] == Decimal("250.00")
    assert schedule[2] >= schedule[0]
