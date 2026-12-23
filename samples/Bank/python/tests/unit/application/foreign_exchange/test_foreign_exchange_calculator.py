from decimal import Decimal

import pytest

from bank.application.foreign_exchange.calculator import ForeignExchangeCalculator
from bank.application.validation import Decision, RiskSignals

calculator = ForeignExchangeCalculator()


@pytest.mark.parametrize(
    ("amount", "mismatch", "new_device", "attempts", "age_days", "expected"),
    [
        (Decimal("100"), False, False, 0, 400, 0),
        (Decimal("5001"), True, False, 1, 400, 45),
        (Decimal("20001"), True, True, 2, 10, 90),
        (Decimal("20001"), True, True, 9, 1, 100),
        (Decimal("5000"), False, True, 0, 30, 10),
    ],
)
def test_score_weighs_the_signals(
    amount: Decimal, mismatch: bool, new_device: bool, attempts: int, age_days: int, expected: int
) -> None:
    assert calculator.score(RiskSignals(amount, mismatch, new_device, attempts, age_days)) == expected


@pytest.mark.parametrize(("score", "expected"), [(80, Decision.BLOCK), (45, Decision.REVIEW), (44, Decision.APPROVE)])
def test_decision_follows_the_thresholds(score: int, expected: Decision) -> None:
    assert calculator.decide(score) == expected


@pytest.mark.parametrize(
    ("amount", "international", "expected"),
    [
        (Decimal("100"), False, Decimal("1.00")),
        (Decimal("100000"), True, Decimal("75.00")),
        (Decimal("5000"), False, Decimal("20.00")),
    ],
)
def test_fee_has_a_floor_a_cap_and_a_surcharge(amount: Decimal, international: bool, expected: Decimal) -> None:
    assert calculator.fee(amount, international) == expected


def test_summary_counts_decisions() -> None:
    summary = calculator.summarize(
        [
            RiskSignals(Decimal(1), False, False, 0, 400),
            RiskSignals(Decimal(1), False, False, 0, 400),
            RiskSignals(Decimal(20_001), True, True, 9, 1),
        ]
    )
    assert summary[Decision.APPROVE] == 2
    assert summary[Decision.BLOCK] == 1
    assert Decision.REVIEW not in summary
