"""Runs month-end processing over every product, one after the other."""

from collections.abc import Sequence
from dataclasses import dataclass
from datetime import date, timedelta
from decimal import Decimal

from bank.application.abstractions import Clock, MonthEndParticipant, MonthEndResult
from bank.domain.dates import add_months


@dataclass(frozen=True)
class MonthEndReport:
    month_end: date
    products: Sequence[MonthEndResult]
    duration: timedelta

    @property
    def total_credited(self) -> Decimal:
        return sum((p.credited for p in self.products), Decimal(0))

    @property
    def total_charged(self) -> Decimal:
        return sum((p.charged for p in self.products), Decimal(0))

    @property
    def contracts(self) -> int:
        return sum(p.contracts for p in self.products)

    @property
    def largest(self) -> MonthEndResult | None:
        return max(self.products, key=lambda p: abs(p.net), default=None)


class MonthEndProcessor:
    def __init__(self, participants: Sequence[MonthEndParticipant], clock: Clock) -> None:
        self._participants = participants
        self._clock = clock

    def run(self, month_end: date) -> MonthEndReport:
        if (month_end + timedelta(days=1)).day != 1:
            raise ValueError("Month-end processing runs on the last day of a month.")
        started = self._clock.now
        results = [p.apply_month_end(month_end) for p in sorted(self._participants, key=lambda p: p.product)]
        return MonthEndReport(month_end, results, self._clock.now - started)


def last_day_of(year: int, month: int) -> date:
    return add_months(date(year, month, 1), 1) - timedelta(days=1)
