"""Who may hold a Fraud product, and on which terms."""

from datetime import date
from decimal import Decimal

from bank.domain.customers import Customer, ProductTier, RiskRating, Segment

ALLOWED_COUNTRIES = ("NL", "BE", "DE", "FR", "LU", "IT", "ES")
MIN_AGE = 0
MAX_AGE = 150


def is_eligible(customer: Customer, today: date) -> bool:
    age = customer.age_on(today)
    if age < MIN_AGE or age > MAX_AGE:
        return False
    if customer.risk == RiskRating.PROHIBITED:
        return False
    return customer.country in ALLOWED_COUNTRIES


def tier_for(customer: Customer, amount: Decimal) -> ProductTier:
    match customer.segment:
        case Segment.PREMIER if amount >= 20_000:
            return ProductTier.GOLD
        case Segment.PREMIER:
            return ProductTier.SILVER
        case Segment.BUSINESS:
            return ProductTier.GOLD if amount >= 40_000 else ProductTier.SILVER
        case _:
            return ProductTier.SILVER if amount >= 5000 else ProductTier.BRONZE


def tier_discount(tier: ProductTier) -> Decimal:
    match tier:
        case ProductTier.GOLD:
            return Decimal("0.0100")
        case ProductTier.SILVER:
            return Decimal("0.0050")
        case _:
            return Decimal(0)


def needs_manual_review(customer: Customer, amount: Decimal) -> bool:
    return customer.risk == RiskRating.HIGH or (customer.risk == RiskRating.MEDIUM and amount > 60_000)
