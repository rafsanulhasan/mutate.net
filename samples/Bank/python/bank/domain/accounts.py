"""Accounts and their bookings."""

from dataclasses import dataclass
from datetime import date, datetime
from decimal import Decimal
from enum import Enum
from uuid import UUID

from bank.domain.errors import AccountNotOpenError, DomainError, InsufficientFundsError


class AccountStatus(Enum):
    OPEN = "Open"
    FROZEN = "Frozen"
    CLOSED = "Closed"


class EntryKind(Enum):
    DEPOSIT = "Deposit"
    WITHDRAWAL = "Withdrawal"
    TRANSFER_IN = "TransferIn"
    TRANSFER_OUT = "TransferOut"
    INTEREST = "Interest"
    FEE = "Fee"
    PAYMENT = "Payment"


@dataclass(frozen=True)
class LedgerEntry:
    """One booking on an account."""

    id: UUID
    account_id: UUID
    amount: Decimal
    currency: str
    kind: EntryKind
    booked_at: datetime
    description: str

    @property
    def is_credit(self) -> bool:
        return self.kind in (EntryKind.DEPOSIT, EntryKind.TRANSFER_IN, EntryKind.INTEREST)

    @property
    def signed_amount(self) -> Decimal:
        return self.amount if self.is_credit else -self.amount


class Account:
    """An account, with its balance and status."""

    def __init__(
        self,
        account_id: UUID,
        customer_id: UUID,
        product: str,
        currency: str,
        opened_on: date,
        overdraft_limit: Decimal = Decimal(0),
    ) -> None:
        self.id = account_id
        self.customer_id = customer_id
        self.product = product
        self.currency = currency
        self.opened_on = opened_on
        self._overdraft_limit = overdraft_limit
        self._balance = Decimal(0)
        self._status = AccountStatus.OPEN

    @property
    def overdraft_limit(self) -> Decimal:
        return self._overdraft_limit

    @property
    def balance(self) -> Decimal:
        return self._balance

    @property
    def status(self) -> AccountStatus:
        return self._status

    @property
    def available(self) -> Decimal:
        return self._balance + self._overdraft_limit

    def credit(self, amount: Decimal) -> None:
        self._ensure_open()
        if amount <= 0:
            raise DomainError("A credit must be positive.")
        self._balance += amount

    def debit(self, amount: Decimal) -> None:
        self._ensure_open()
        if amount <= 0:
            raise DomainError("A debit must be positive.")
        if amount > self.available:
            raise InsufficientFundsError(self.id, amount, self.available)
        self._balance -= amount

    def freeze(self) -> None:
        if self._status == AccountStatus.CLOSED:
            raise AccountNotOpenError(self.id, self._status)
        self._status = AccountStatus.FROZEN

    def unfreeze(self) -> None:
        if self._status == AccountStatus.FROZEN:
            self._status = AccountStatus.OPEN

    def close(self) -> None:
        if self._balance != 0:
            raise DomainError(f"Account {self.id} still holds {self._balance}.")
        self._status = AccountStatus.CLOSED

    def change_overdraft(self, limit: Decimal) -> None:
        if limit < 0:
            raise DomainError("An overdraft limit cannot be negative.")
        if self._balance < -limit:
            raise DomainError("The balance is below the new limit.")
        self._overdraft_limit = limit

    def _ensure_open(self) -> None:
        if self._status != AccountStatus.OPEN:
            raise AccountNotOpenError(self.id, self._status)
