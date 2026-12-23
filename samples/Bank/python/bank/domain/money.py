"""Amounts of money."""

from __future__ import annotations

from dataclasses import dataclass
from decimal import Decimal

from bank.domain import currencies, formatting
from bank.domain.errors import CurrencyMismatchError


@dataclass(frozen=True)
class Money:
    """An amount in one currency."""

    amount: Decimal
    currency: str

    @staticmethod
    def zero(currency: str) -> Money:
        return Money(Decimal(0), currency)

    @property
    def is_zero(self) -> bool:
        return self.amount == 0

    @property
    def is_negative(self) -> bool:
        return self.amount < 0

    def __add__(self, other: Money) -> Money:
        self._ensure_same_currency(other)
        return Money(self.amount + other.amount, self.currency)

    def __sub__(self, other: Money) -> Money:
        self._ensure_same_currency(other)
        return Money(self.amount - other.amount, self.currency)

    def __gt__(self, other: Money) -> bool:
        self._ensure_same_currency(other)
        return self.amount > other.amount

    def __lt__(self, other: Money) -> bool:
        self._ensure_same_currency(other)
        return self.amount < other.amount

    def __ge__(self, other: Money) -> bool:
        return not self < other

    def __le__(self, other: Money) -> bool:
        return not self > other

    def __mul__(self, factor: Decimal) -> Money:
        return Money(self.amount * factor, self.currency)

    def __neg__(self) -> Money:
        return Money(-self.amount, self.currency)

    def __abs__(self) -> Money:
        return -self if self.amount < 0 else self

    def rounded(self) -> Money:
        """To the decimal places of the currency, half to even."""
        return Money(round(self.amount, currencies.decimal_places(self.currency)), self.currency)

    def __str__(self) -> str:
        return f"{formatting.grouped(self.amount, currencies.decimal_places(self.currency))} {self.currency}"

    def _ensure_same_currency(self, other: Money) -> None:
        if self.currency != other.currency:
            raise CurrencyMismatchError(self.currency, other.currency)
