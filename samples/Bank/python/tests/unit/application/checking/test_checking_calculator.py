from decimal import Decimal

import pytest

from bank.application.checking.calculator import CheckingCalculator

calculator = CheckingCalculator()


@pytest.mark.parametrize(
    ("balance", "tenure", "expected"),
    [
        (Decimal("2499"), 0, Decimal("0.0010")),
        (Decimal("2500"), 12, Decimal("0.0015")),
        (Decimal("25000"), 30, Decimal("0.0050")),
        (Decimal("50000"), 36, Decimal("0.0050")),
    ],
)
def test_annual_rate_follows_the_balance_tiers(balance: Decimal, tenure: int, expected: Decimal) -> None:
    assert calculator.annual_rate(balance, tenure) == expected


@pytest.mark.parametrize(
    ("balance", "tenure", "expected"),
    [(Decimal("0"), 0, Decimal("0")), (Decimal("3000"), 0, Decimal("0.38")), (Decimal("26000"), 30, Decimal("10.83"))],
)
def test_monthly_interest_is_rounded_to_cents(balance: Decimal, tenure: int, expected: Decimal) -> None:
    assert calculator.monthly_interest(balance, tenure) == expected


@pytest.mark.parametrize(
    ("balance", "transactions", "expected"),
    [
        (Decimal("499"), 23, Decimal("7.80")),
        (Decimal("500"), 20, Decimal("0.00")),
        (Decimal("510"), 1020, Decimal("25.00")),
    ],
)
def test_fee_charges_low_balances_and_extra_transactions_up_to_the_cap(
    balance: Decimal, transactions: int, expected: Decimal
) -> None:
    assert calculator.fee(balance, transactions) == expected


def test_projection_compounds_interest_less_fees() -> None:
    assert calculator.project(Decimal(2500), 12, 0) == Decimal("2503.72")


def test_interest_schedule_has_a_line_per_month() -> None:
    schedule = calculator.interest_schedule(Decimal(25_000), 3, 23)
    assert len(schedule) == 3
    assert schedule[0] == Decimal("5.21")
    assert schedule[2] >= schedule[0]
