"""Customers and how the bank rates them."""

from dataclasses import dataclass
from datetime import date
from decimal import Decimal
from enum import Enum, IntEnum
from uuid import UUID

from bank.domain.dates import add_months


class RiskRating(IntEnum):
    LOW = 0
    MEDIUM = 1
    HIGH = 2
    PROHIBITED = 3


class Segment(Enum):
    RETAIL = "Retail"
    PREMIER = "Premier"
    BUSINESS = "Business"


class ProductTier(IntEnum):
    BRONZE = 0
    SILVER = 1
    GOLD = 2


@dataclass(frozen=True)
class Customer:
    """A customer of the bank."""

    id: UUID
    name: str
    date_of_birth: date
    country: str
    risk: RiskRating
    segment: Segment
    monthly_income: Decimal

    def age_on(self, today: date) -> int:
        age = today.year - self.date_of_birth.year
        if self.date_of_birth > add_months(today, -12 * age):
            age -= 1
        return age

    def is_adult_on(self, today: date) -> bool:
        return self.age_on(today) >= 18

    @property
    def display_name(self) -> str:
        return f"{self.name} (business)" if self.segment == Segment.BUSINESS else self.name
