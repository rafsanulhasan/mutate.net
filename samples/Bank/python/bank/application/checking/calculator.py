"""Interest and fees of the Checking product."""

from collections.abc import Sequence
from decimal import Decimal

BASE_RATE = Decimal("0.0010")
RATE_CAP = Decimal("0.0050")
MONTHLY_FEE = Decimal("7.50")
MINIMUM_BALANCE = Decimal(500)
FREE_TRANSACTIONS = 20
PER_TRANSACTION_FEE = Decimal("0.10")
FEE_CAP = Decimal("25.00")


class CheckingCalculator:
    def annual_rate(self, balance: Decimal, tenure_months: int) -> Decimal:
        rate = BASE_RATE
        if balance >= 25_000:
            rate += Decimal("0.0015")
        elif balance >= 2500:
            rate += Decimal("0.0005")
        if tenure_months > 24:
            rate += Decimal("0.0025")
        return min(rate, RATE_CAP)

    def monthly_interest(self, balance: Decimal, tenure_months: int) -> Decimal:
        if balance <= 0:
            return Decimal(0)
        return round(balance * self.annual_rate(balance, tenure_months) / 12, 2)

    def fee(self, balance: Decimal, transactions: int) -> Decimal:
        fee = MONTHLY_FEE if balance < MINIMUM_BALANCE else Decimal(0)
        extra = max(0, transactions - FREE_TRANSACTIONS)
        fee += extra * PER_TRANSACTION_FEE
        return min(fee, FEE_CAP)

    def project(self, balance: Decimal, months: int, tenure_months: int) -> Decimal:
        projected = balance
        for month in range(months):
            projected += self.monthly_interest(projected, tenure_months + month) - self.fee(projected, 0)
        return round(projected, 2)

    def interest_schedule(self, balance: Decimal, months: int, tenure_months: int) -> Sequence[Decimal]:
        return [self.monthly_interest(balance, tenure_months + month) for month in range(months)]
