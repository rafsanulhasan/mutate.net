"""In-memory repositories, notifications, exchange rates and the clock."""

import time
from collections.abc import Callable, Mapping
from dataclasses import dataclass
from datetime import datetime, timedelta, timezone
from decimal import Decimal
from typing import Generic, TypeVar
from uuid import UUID

from bank.application.abstractions import Clock, ProductContract
from bank.domain.accounts import Account, LedgerEntry
from bank.domain.customers import Customer
from bank.infrastructure.options import InfrastructureOptions

T = TypeVar("T")


class InMemoryStore(Generic[T]):
    """An in-memory table with an optional simulated latency."""

    def __init__(self, options: InfrastructureOptions) -> None:
        self._options = options
        self._items: dict[UUID, T] = {}

    def _delay(self) -> None:
        if self._options.latency > timedelta(0):
            time.sleep(self._options.latency.total_seconds())

    def _find(self, item_id: UUID) -> T | None:
        self._delay()
        return self._items.get(item_id)

    def _put(self, item_id: UUID, item: T) -> None:
        self._delay()
        self._items[item_id] = item

    def _where(self, predicate: Callable[[T], bool]) -> list[T]:
        self._delay()
        return [item for item in self._items.values() if predicate(item)]


class InMemoryCustomerRepository(InMemoryStore[Customer]):
    def get(self, customer_id: UUID) -> Customer | None:
        return self._find(customer_id)

    def add(self, customer: Customer) -> None:
        self._put(customer.id, customer)

    def update(self, customer: Customer) -> None:
        self._put(customer.id, customer)

    def all(self) -> list[Customer]:
        return self._where(lambda _: True)


class InMemoryAccountRepository(InMemoryStore[Account]):
    def get(self, account_id: UUID) -> Account | None:
        return self._find(account_id)

    def add(self, account: Account) -> None:
        self._put(account.id, account)

    def by_customer(self, customer_id: UUID) -> list[Account]:
        return self._where(lambda a: a.customer_id == customer_id)

    def all(self) -> list[Account]:
        return self._where(lambda _: True)


class InMemoryLedger(InMemoryStore[LedgerEntry]):
    def post(self, entry: LedgerEntry) -> None:
        self._put(entry.id, entry)

    def for_account(self, account_id: UUID) -> list[LedgerEntry]:
        return sorted(self._where(lambda e: e.account_id == account_id), key=lambda e: e.booked_at)


class InMemoryContractRepository(InMemoryStore[ProductContract]):
    def __init__(self, product: str, options: InfrastructureOptions) -> None:
        super().__init__(options)
        self._product = product

    @property
    def product(self) -> str:
        return self._product

    def add(self, contract: ProductContract) -> None:
        self._put(contract.id, contract)

    def all(self) -> list[ProductContract]:
        return self._where(lambda _: True)

    def by_customer(self, customer_id: UUID) -> list[ProductContract]:
        return self._where(lambda c: c.customer_id == customer_id)


@dataclass(frozen=True)
class Notification:
    customer_id: UUID
    template: str
    values: Mapping[str, str]


class InMemoryNotificationSender:
    """Keeps sent notifications, so tests and the back office can read them."""

    def __init__(self) -> None:
        self._sent: list[Notification] = []

    @property
    def sent(self) -> tuple[Notification, ...]:
        return tuple(self._sent)

    def send(self, customer_id: UUID, template: str, values: Mapping[str, str]) -> None:
        self._sent.append(Notification(customer_id, template, values))


_TO_EURO = {
    ("USD", "EUR"): Decimal("0.92"),
    ("GBP", "EUR"): Decimal("1.17"),
    ("CHF", "EUR"): Decimal("1.05"),
    ("SEK", "EUR"): Decimal("0.087"),
    ("JPY", "EUR"): Decimal("0.0061"),
}


class StaticExchangeRates:
    def rate(self, source: str, target: str) -> Decimal | None:
        if source == target:
            return Decimal(1)
        match (source, target):
            case (_, "EUR") if (source, target) in _TO_EURO:
                return _TO_EURO[source, target]
            case ("EUR", _) if (target, "EUR") in _TO_EURO:
                return round(1 / _TO_EURO[target, "EUR"], 6)
            case _ if (source, "EUR") in _TO_EURO and (target, "EUR") in _TO_EURO:
                return round(_TO_EURO[source, "EUR"] / _TO_EURO[target, "EUR"], 6)
            case _:
                return None


class SystemClock(Clock):
    def __init__(self, options: InfrastructureOptions) -> None:
        self._options = options

    @property
    def now(self) -> datetime:
        return self._options.fixed_now or datetime.now(timezone.utc)
