"""Risk scoring and charges of the Payments product."""

from collections import Counter
from collections.abc import Iterable, Mapping
from decimal import Decimal

from bank.application.validation import Decision, RiskSignals

HIGH_AMOUNT = Decimal(10_000)
MEDIUM_AMOUNT = Decimal(2500)
REVIEW_AT = 40
BLOCK_AT = 70
FEE_RATE = Decimal("0.0015")
MINIMUM_FEE = Decimal("0.50")
MAXIMUM_FEE = Decimal("25.00")
INTERNATIONAL_SURCHARGE = Decimal("2.50")


class PaymentsCalculator:
    def score(self, signals: RiskSignals) -> int:
        score = 0
        if signals.amount > HIGH_AMOUNT:
            score += 30
        elif signals.amount > MEDIUM_AMOUNT:
            score += 15
        if signals.country_mismatch:
            score += 25
        if signals.new_device:
            score += 10
        score += min(signals.recent_attempts * 5, 20)
        if signals.account_age_days < 30:
            score += 15
        return min(max(score, 0), 100)

    def decide(self, score: int) -> Decision:
        if score >= BLOCK_AT:
            return Decision.BLOCK
        if score >= REVIEW_AT:
            return Decision.REVIEW
        return Decision.APPROVE

    def fee(self, amount: Decimal, international: bool) -> Decimal:
        fee = max(MINIMUM_FEE, round(amount * FEE_RATE, 2))
        if international:
            fee += INTERNATIONAL_SURCHARGE
        return min(fee, MAXIMUM_FEE)

    def summarize(self, batch: Iterable[RiskSignals]) -> Mapping[Decision, int]:
        """How many of the batch get each decision."""
        return dict(Counter(self.decide(self.score(signals)) for signals in batch))
