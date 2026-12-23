"""Broken business rules, as exceptions."""

from __future__ import annotations

from decimal import Decimal
from typing import TYPE_CHECKING
from uuid import UUID

if TYPE_CHECKING:
    from bank.domain.accounts import AccountStatus


class DomainError(Exception):
    """A broken business rule."""


class InsufficientFundsError(DomainError):
    """Raised when an account cannot cover a debit."""

    def __init__(self, account: UUID, requested: Decimal, available: Decimal) -> None:
        super().__init__(f"Account {account} has {available} available, {requested} requested.")
        self.requested = requested
        self.available = available


class AccountNotOpenError(DomainError):
    """Raised when an operation needs an account that is not open."""

    def __init__(self, account: UUID, status: AccountStatus) -> None:
        super().__init__(f"Account {account} is {status.value}.")


class CurrencyMismatchError(DomainError):
    """Raised when amounts in different currencies are combined."""

    def __init__(self, left: str, right: str) -> None:
        super().__init__(f"Cannot combine {left} and {right}.")
