"""Validation rules, and the requests the products share."""

from collections.abc import Callable
from dataclasses import dataclass
from decimal import Decimal
from enum import Enum
from typing import Generic, TypeVar
from uuid import UUID

from bank.domain.results import Error

T = TypeVar("T")

NIL_ID = UUID(int=0)


class Validator(Generic[T]):
    """A list of rules over a request; each broken rule is an error with a code."""

    def __init__(self) -> None:
        self._rules: list[tuple[Callable[[T], bool], Error]] = []

    def _rule_for(self, rule: Callable[[T], bool], code: str, message: str) -> None:
        self._rules.append((rule, Error(code, message)))

    def validate(self, request: T) -> list[Error]:
        errors: list[Error] = []
        for rule, error in self._rules:
            if not rule(request):
                errors.append(error)
        return errors

    def is_valid(self, request: T) -> bool:
        return len(self.validate(request)) == 0


@dataclass(frozen=True)
class ProductRequest:
    """A request for a product."""

    customer_id: UUID
    amount: Decimal
    term_months: int
    currency: str
    purpose: str | None = None


@dataclass(frozen=True)
class RiskSignals:
    """Signals a scoring product weighs."""

    amount: Decimal
    country_mismatch: bool
    new_device: bool
    recent_attempts: int
    account_age_days: int


class Decision(Enum):
    APPROVE = "Approve"
    REVIEW = "Review"
    BLOCK = "Block"
