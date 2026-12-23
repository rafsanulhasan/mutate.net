"""What the services need from the outside world, and the contracts they share."""

from collections.abc import Mapping, Sequence
from dataclasses import dataclass
from datetime import date, datetime, timezone
from decimal import Decimal
from typing import Protocol
from uuid import UUID

from bank.domain.accounts import Account, LedgerEntry
from bank.domain.customers import Customer, ProductTier
from bank.domain.dates import add_months


class Clock(Protocol):
    @property
    def now(self) -> datetime: ...

    @property
    def today(self) -> date:
        return self.now.astimezone(timezone.utc).date()


class CustomerRepository(Protocol):
    def get(self, customer_id: UUID) -> Customer | None: ...

    def add(self, customer: Customer) -> None: ...

    def update(self, customer: Customer) -> None: ...

    def all(self) -> Sequence[Customer]: ...


class AccountRepository(Protocol):
    def get(self, account_id: UUID) -> Account | None: ...

    def add(self, account: Account) -> None: ...

    def by_customer(self, customer_id: UUID) -> Sequence[Account]: ...

    def all(self) -> Sequence[Account]: ...


class Ledger(Protocol):
    def post(self, entry: LedgerEntry) -> None: ...

    def for_account(self, account_id: UUID) -> Sequence[LedgerEntry]: ...


class NotificationSender(Protocol):
    def send(self, customer_id: UUID, template: str, values: Mapping[str, str]) -> None: ...


class ExchangeRates(Protocol):
    def rate(self, source: str, target: str) -> Decimal | None: ...


@dataclass(frozen=True)
class ProductContract:
    """A product held by a customer, kept by the product's own repository."""

    id: UUID
    customer_id: UUID
    account_id: UUID
    product: str
    amount: Decimal
    term_months: int
    rate: Decimal
    tier: ProductTier
    starts_on: date

    @property
    def ends_on(self) -> date:
        return date.max if self.term_months == 0 else add_months(self.starts_on, self.term_months)

    def is_active_on(self, day: date) -> bool:
        return day >= self.starts_on and day < self.ends_on


class ContractRepository(Protocol):
    @property
    def product(self) -> str: ...

    def add(self, contract: ProductContract) -> None: ...

    def all(self) -> Sequence[ProductContract]: ...

    def by_customer(self, customer_id: UUID) -> Sequence[ProductContract]: ...


@dataclass(frozen=True)
class MonthEndResult:
    product: str
    contracts: int
    credited: Decimal
    charged: Decimal

    @property
    def net(self) -> Decimal:
        return self.credited - self.charged


class MonthEndParticipant(Protocol):
    """A product that takes part in month-end processing."""

    @property
    def product(self) -> str: ...

    def apply_month_end(self, month_end: date) -> MonthEndResult: ...
