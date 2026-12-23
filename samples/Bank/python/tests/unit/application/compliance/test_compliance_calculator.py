from decimal import Decimal

import pytest

from bank.application.compliance.calculator import ComplianceCalculator
from bank.application.validation import Decision, RiskSignals

calculator = ComplianceCalculator()


@pytest.mark.parametrize(
    ("amount", "mismatch", "new_device", "attempts", "age_days", "expected"),
    [
        (Decimal("100"), False, False, 0, 400, 0),
        (Decimal("3001"), True, False, 1, 400, 45),
        (Decimal("15001"), True, True, 2, 10, 90),
        (Decimal("15001"), True, True, 9, 1, 100),
        (Decimal("3000"), False, True, 0, 30, 10),
    ],
)
def test_score_weighs_the_signals(
    amount: Decimal, mismatch: bool, new_device: bool, attempts: int, age_days: int, expected: int
) -> None:
    assert calculator.score(RiskSignals(amount, mismatch, new_device, attempts, age_days)) == expected


@pytest.mark.parametrize(("score", "expected"), [(60, Decision.BLOCK), (30, Decision.REVIEW), (29, Decision.APPROVE)])
def test_decision_follows_the_thresholds(score: int, expected: Decision) -> None:
    assert calculator.decide(score) == expected


@pytest.mark.parametrize(
    ("amount", "international", "expected"),
    [
        (Decimal("100"), False, Decimal("0.10")),
        (Decimal("100000"), True, Decimal("10.00")),
        (Decimal("5000"), False, Decimal("5.00")),
    ],
)
def test_fee_has_a_floor_a_cap_and_a_surcharge(amount: Decimal, international: bool, expected: Decimal) -> None:
    assert calculator.fee(amount, international) == expected


def test_summary_counts_decisions() -> None:
    summary = calculator.summarize(
        [
            RiskSignals(Decimal(1), False, False, 0, 400),
            RiskSignals(Decimal(1), False, False, 0, 400),
            RiskSignals(Decimal(15_001), True, True, 9, 1),
        ]
    )
    assert summary[Decision.APPROVE] == 2
    assert summary[Decision.BLOCK] == 1
    assert Decision.REVIEW not in summary
