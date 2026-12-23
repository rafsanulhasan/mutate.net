"""Pricing and affordability of the PersonalLoan product."""

from collections.abc import Sequence
from dataclasses import dataclass
from decimal import Decimal

from bank.domain.customers import RiskRating

BASE_APR = Decimal("0.0690")
MIN_APR = Decimal("0.0450")
MAX_APR = Decimal("0.1600")
LONG_TERM_MONTHS = 60
MAX_DEBT_RATIO = Decimal("0.25")


@dataclass(frozen=True)
class AmortizationLine:
    month: int
    payment: Decimal
    interest: Decimal
    principal: Decimal
    remaining: Decimal


class PersonalLoanCalculator:
    def apr(self, risk: RiskRating, months: int) -> Decimal:
        match risk:
            case RiskRating.LOW:
                margin = Decimal(0)
            case RiskRating.MEDIUM:
                margin = Decimal("0.015")
            case RiskRating.HIGH:
                margin = Decimal("0.04")
            case _:
                margin = Decimal("0.08")
        apr = BASE_APR + margin
        if months > LONG_TERM_MONTHS:
            apr += Decimal("0.005")
        return min(max(apr, MIN_APR), MAX_APR)

    def monthly_payment(self, principal: Decimal, months: int, annual_rate: Decimal) -> Decimal:
        if principal <= 0 or months <= 0:
            return Decimal(0)
        if annual_rate == 0:
            return round(principal / months, 2)
        r = annual_rate / 12
        factor = Decimal(1)
        for _ in range(months):
            factor *= 1 + r
        return round(principal * r * factor / (factor - 1), 2)

    def total_interest(self, principal: Decimal, months: int, annual_rate: Decimal) -> Decimal:
        return self.monthly_payment(principal, months, annual_rate) * months - principal

    def is_affordable(self, payment: Decimal, monthly_income: Decimal) -> bool:
        return monthly_income > 0 and payment / monthly_income <= MAX_DEBT_RATIO

    def schedule(self, principal: Decimal, months: int, annual_rate: Decimal) -> Sequence[AmortizationLine]:
        lines: list[AmortizationLine] = []
        payment = self.monthly_payment(principal, months, annual_rate)
        remaining = principal
        for month in range(1, months + 1):
            interest = round(remaining * annual_rate / 12, 2)
            part = remaining if month == months else payment - interest
            remaining -= part
            lines.append(AmortizationLine(month, part + interest, interest, part, remaining))
        return lines
