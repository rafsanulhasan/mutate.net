from decimal import Decimal

import pytest

from bank.application.rewards.calculator import RewardsCalculator

calculator = RewardsCalculator()


@pytest.mark.parametrize(
    ("balance", "tenure", "expected"),
    [
        (Decimal("999"), 0, Decimal("0.0050")),
        (Decimal("1000"), 12, Decimal("0.0070")),
        (Decimal("10000"), 30, Decimal("0.0100")),
        (Decimal("20000"), 36, Decimal("0.0100")),
    ],
)
def test_annual_rate_follows_the_balance_tiers(balance: Decimal, tenure: int, expected: Decimal) -> None:
    assert calculator.annual_rate(balance, tenure) == expected


@pytest.mark.parametrize(
    ("balance", "tenure", "expected"),
    [(Decimal("0"), 0, Decimal("0")), (Decimal("1500"), 0, Decimal("0.88")), (Decimal("11000"), 30, Decimal("9.17"))],
)
def test_monthly_interest_is_rounded_to_cents(balance: Decimal, tenure: int, expected: Decimal) -> None:
    assert calculator.monthly_interest(balance, tenure) == expected


@pytest.mark.parametrize(
    ("balance", "transactions", "expected"),
    [
        (Decimal("249"), 13, Decimal("2.15")),
        (Decimal("250"), 10, Decimal("0.00")),
        (Decimal("260"), 1010, Decimal("6.00")),
    ],
)
def test_fee_charges_low_balances_and_extra_transactions_up_to_the_cap(
    balance: Decimal, transactions: int, expected: Decimal
) -> None:
    assert calculator.fee(balance, transactions) == expected


def test_projection_compounds_interest_less_fees() -> None:
    assert calculator.project(Decimal(1000), 12, 0) == Decimal("1007.03")


def test_interest_schedule_has_a_line_per_month() -> None:
    schedule = calculator.interest_schedule(Decimal(10_000), 3, 23)
    assert len(schedule) == 3
    assert schedule[0] == Decimal("7.08")
    assert schedule[2] >= schedule[0]
