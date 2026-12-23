"""A bank over the in-memory infrastructure, for the tests of its services."""

from datetime import date, datetime, timedelta, timezone
from decimal import Decimal
from uuid import uuid4

from bank.application.customers.service import RegisterCustomer
from bank.application.validation import ProductRequest
from bank.composition import Bank
from bank.domain.customers import Customer, Segment
from bank.infrastructure.options import InfrastructureOptions

NOW = datetime(2026, 6, 15, 10, 0, 0, tzinfo=timezone.utc)


class BankFixture:
    def __init__(self, latency: timedelta = timedelta(0)) -> None:
        self.bank = Bank(InfrastructureOptions(latency=latency, fixed_now=NOW))

    def new_customer(
        self,
        country: str = "NL",
        segment: Segment = Segment.RETAIL,
        income: Decimal = Decimal(4000),
        birth_year: int = 1985,
    ) -> Customer:
        name = f"Customer {uuid4().hex[:8]}"
        result = self.bank.customer_service.register(
            RegisterCustomer(name, date(birth_year, 3, 1), country, segment, income)
        )
        assert result.is_success, result.errors
        return result.value

    def seed(self) -> None:
        """A small book of customers and products."""
        for i in range(6):
            customer = self.new_customer(
                segment=Segment.PREMIER if i % 3 == 0 else Segment.RETAIL, income=Decimal(3000 + i * 500)
            )
            savings = self.bank.savings.open(ProductRequest(customer.id, Decimal(1500 + i * 1000), 0, "EUR"))
            assert savings.is_success, savings.errors
            payments = self.bank.payments.open(ProductRequest(customer.id, Decimal(250), 0, "EUR"))
            assert payments.is_success, payments.errors
