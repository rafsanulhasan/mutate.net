"""Portfolio figures across products, for management reports."""

from collections.abc import Mapping, Sequence
from dataclasses import dataclass
from decimal import Decimal
from uuid import UUID

from bank.application.abstractions import Clock, ContractRepository, CustomerRepository
from bank.domain.customers import RiskRating


@dataclass(frozen=True)
class ExposureLine:
    product: str
    contracts: int
    amount: Decimal
    average_rate: Decimal


@dataclass(frozen=True)
class CustomerExposure:
    customer_id: UUID
    amount: Decimal


class ReportingService:
    def __init__(self, stores: Sequence[ContractRepository], customers: CustomerRepository, clock: Clock) -> None:
        self._stores = stores
        self._customers = customers
        self._clock = clock

    def exposure(self) -> Sequence[ExposureLine]:
        """The active contracts of each product, by product code."""
        lines: list[ExposureLine] = []
        for store in sorted(self._stores, key=lambda s: s.product):
            active = [c for c in store.all() if c.is_active_on(self._clock.today)]
            if len(active) == 0:
                continue
            amount = sum((c.amount for c in active), Decimal(0))
            weighted = Decimal(0) if amount == 0 else sum((c.rate * c.amount for c in active), Decimal(0)) / amount
            lines.append(ExposureLine(store.product, len(active), amount, round(weighted, 4)))
        return lines

    def exposure_by_risk(self) -> Mapping[RiskRating, Decimal]:
        risk = {c.id: c.risk for c in self._customers.all()}
        totals: dict[RiskRating, Decimal] = {}
        for store in self._stores:
            for contract in store.all():
                rating = risk.get(contract.customer_id, RiskRating.HIGH)
                totals[rating] = totals.get(rating, Decimal(0)) + contract.amount
        return totals

    def top_customers(self, count: int) -> Sequence[CustomerExposure]:
        if count <= 0:
            raise ValueError("The count must be positive.")
        amounts: dict[UUID, Decimal] = {}
        for store in self._stores:
            for contract in store.all():
                amounts[contract.customer_id] = amounts.get(contract.customer_id, Decimal(0)) + contract.amount
        ranked = sorted(amounts.items(), key=lambda item: (-item[1], item[0]))
        return [CustomerExposure(customer_id, amount) for customer_id, amount in ranked[:count]]
