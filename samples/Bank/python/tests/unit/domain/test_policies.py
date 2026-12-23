from datetime import date
from decimal import Decimal
from uuid import uuid4

import pytest

from bank.domain.customers import Customer, ProductTier, RiskRating, Segment
from bank.domain.products import (
    car_loan_policy,
    checking_policy,
    compliance_policy,
    credit_card_policy,
    foreign_exchange_policy,
    fraud_policy,
    mortgage_policy,
    payments_policy,
    personal_loan_policy,
    rewards_policy,
    savings_policy,
    term_deposit_policy,
)

TODAY = date(2026, 6, 15)


def person(
    birth_year: int, country: str, risk: RiskRating = RiskRating.LOW, segment: Segment = Segment.RETAIL
) -> Customer:
    return Customer(uuid4(), "P", date(birth_year, 1, 1), country, risk, segment, Decimal(3000))


def test_savings_eligibility() -> None:
    assert savings_policy.is_eligible(person(1980, "NL"), TODAY)
    assert not savings_policy.is_eligible(person(1980, "PT"), TODAY)
    assert not savings_policy.is_eligible(person(1980, "NL", RiskRating.PROHIBITED), TODAY)
    assert not savings_policy.is_eligible(person(2009, "NL"), TODAY)


@pytest.mark.parametrize(
    ("segment", "amount", "expected"),
    [
        (Segment.PREMIER, Decimal("10000"), ProductTier.GOLD),
        (Segment.BUSINESS, Decimal("10000"), ProductTier.SILVER),
        (Segment.RETAIL, Decimal("2500"), ProductTier.SILVER),
        (Segment.RETAIL, Decimal("2499"), ProductTier.BRONZE),
    ],
)
def test_savings_tiers(segment: Segment, amount: Decimal, expected: ProductTier) -> None:
    assert savings_policy.tier_for(person(1980, "NL", segment=segment), amount) == expected


def test_checking_eligibility() -> None:
    assert checking_policy.is_eligible(person(1980, "NL"), TODAY)
    assert not checking_policy.is_eligible(person(1980, "PT"), TODAY)
    assert not checking_policy.is_eligible(person(1980, "NL", RiskRating.PROHIBITED), TODAY)
    assert not checking_policy.is_eligible(person(2011, "NL"), TODAY)


@pytest.mark.parametrize(
    ("segment", "amount", "expected"),
    [
        (Segment.PREMIER, Decimal("20000"), ProductTier.GOLD),
        (Segment.BUSINESS, Decimal("20000"), ProductTier.SILVER),
        (Segment.RETAIL, Decimal("5000"), ProductTier.SILVER),
        (Segment.RETAIL, Decimal("4999"), ProductTier.BRONZE),
    ],
)
def test_checking_tiers(segment: Segment, amount: Decimal, expected: ProductTier) -> None:
    assert checking_policy.tier_for(person(1980, "NL", segment=segment), amount) == expected


def test_term_deposit_eligibility() -> None:
    assert term_deposit_policy.is_eligible(person(1980, "NL"), TODAY)
    assert not term_deposit_policy.is_eligible(person(1980, "PT"), TODAY)
    assert not term_deposit_policy.is_eligible(person(1980, "NL", RiskRating.PROHIBITED), TODAY)
    assert not term_deposit_policy.is_eligible(person(2009, "NL"), TODAY)


@pytest.mark.parametrize(
    ("segment", "amount", "expected"),
    [
        (Segment.PREMIER, Decimal("30000"), ProductTier.GOLD),
        (Segment.BUSINESS, Decimal("30000"), ProductTier.SILVER),
        (Segment.RETAIL, Decimal("7500"), ProductTier.SILVER),
        (Segment.RETAIL, Decimal("7499"), ProductTier.BRONZE),
    ],
)
def test_term_deposit_tiers(segment: Segment, amount: Decimal, expected: ProductTier) -> None:
    assert term_deposit_policy.tier_for(person(1980, "NL", segment=segment), amount) == expected


def test_rewards_eligibility() -> None:
    assert rewards_policy.is_eligible(person(1980, "NL"), TODAY)
    assert not rewards_policy.is_eligible(person(1980, "PT"), TODAY)
    assert not rewards_policy.is_eligible(person(1980, "NL", RiskRating.PROHIBITED), TODAY)
    assert not rewards_policy.is_eligible(person(2009, "NL"), TODAY)


@pytest.mark.parametrize(
    ("segment", "amount", "expected"),
    [
        (Segment.PREMIER, Decimal("40000"), ProductTier.GOLD),
        (Segment.BUSINESS, Decimal("40000"), ProductTier.SILVER),
        (Segment.RETAIL, Decimal("10000"), ProductTier.SILVER),
        (Segment.RETAIL, Decimal("9999"), ProductTier.BRONZE),
    ],
)
def test_rewards_tiers(segment: Segment, amount: Decimal, expected: ProductTier) -> None:
    assert rewards_policy.tier_for(person(1980, "NL", segment=segment), amount) == expected


def test_mortgage_eligibility() -> None:
    assert mortgage_policy.is_eligible(person(1980, "NL"), TODAY)
    assert not mortgage_policy.is_eligible(person(1980, "PT"), TODAY)
    assert not mortgage_policy.is_eligible(person(1980, "NL", RiskRating.PROHIBITED), TODAY)
    assert not mortgage_policy.is_eligible(person(2006, "NL"), TODAY)


@pytest.mark.parametrize(
    ("segment", "amount", "expected"),
    [
        (Segment.PREMIER, Decimal("10000"), ProductTier.GOLD),
        (Segment.BUSINESS, Decimal("10000"), ProductTier.SILVER),
        (Segment.RETAIL, Decimal("2500"), ProductTier.SILVER),
        (Segment.RETAIL, Decimal("2499"), ProductTier.BRONZE),
    ],
)
def test_mortgage_tiers(segment: Segment, amount: Decimal, expected: ProductTier) -> None:
    assert mortgage_policy.tier_for(person(1980, "NL", segment=segment), amount) == expected


def test_personal_loan_eligibility() -> None:
    assert personal_loan_policy.is_eligible(person(1980, "NL"), TODAY)
    assert not personal_loan_policy.is_eligible(person(1980, "PT"), TODAY)
    assert not personal_loan_policy.is_eligible(person(1980, "NL", RiskRating.PROHIBITED), TODAY)
    assert not personal_loan_policy.is_eligible(person(2009, "NL"), TODAY)


@pytest.mark.parametrize(
    ("segment", "amount", "expected"),
    [
        (Segment.PREMIER, Decimal("20000"), ProductTier.GOLD),
        (Segment.BUSINESS, Decimal("20000"), ProductTier.SILVER),
        (Segment.RETAIL, Decimal("5000"), ProductTier.SILVER),
        (Segment.RETAIL, Decimal("4999"), ProductTier.BRONZE),
    ],
)
def test_personal_loan_tiers(segment: Segment, amount: Decimal, expected: ProductTier) -> None:
    assert personal_loan_policy.tier_for(person(1980, "NL", segment=segment), amount) == expected


def test_car_loan_eligibility() -> None:
    assert car_loan_policy.is_eligible(person(1980, "NL"), TODAY)
    assert not car_loan_policy.is_eligible(person(1980, "PT"), TODAY)
    assert not car_loan_policy.is_eligible(person(1980, "NL", RiskRating.PROHIBITED), TODAY)
    assert not car_loan_policy.is_eligible(person(2009, "NL"), TODAY)


@pytest.mark.parametrize(
    ("segment", "amount", "expected"),
    [
        (Segment.PREMIER, Decimal("30000"), ProductTier.GOLD),
        (Segment.BUSINESS, Decimal("30000"), ProductTier.SILVER),
        (Segment.RETAIL, Decimal("7500"), ProductTier.SILVER),
        (Segment.RETAIL, Decimal("7499"), ProductTier.BRONZE),
    ],
)
def test_car_loan_tiers(segment: Segment, amount: Decimal, expected: ProductTier) -> None:
    assert car_loan_policy.tier_for(person(1980, "NL", segment=segment), amount) == expected


def test_credit_card_eligibility() -> None:
    assert credit_card_policy.is_eligible(person(1980, "NL"), TODAY)
    assert not credit_card_policy.is_eligible(person(1980, "PT"), TODAY)
    assert not credit_card_policy.is_eligible(person(1980, "NL", RiskRating.PROHIBITED), TODAY)
    assert not credit_card_policy.is_eligible(person(2009, "NL"), TODAY)


@pytest.mark.parametrize(
    ("segment", "amount", "expected"),
    [
        (Segment.PREMIER, Decimal("40000"), ProductTier.GOLD),
        (Segment.BUSINESS, Decimal("40000"), ProductTier.SILVER),
        (Segment.RETAIL, Decimal("10000"), ProductTier.SILVER),
        (Segment.RETAIL, Decimal("9999"), ProductTier.BRONZE),
    ],
)
def test_credit_card_tiers(segment: Segment, amount: Decimal, expected: ProductTier) -> None:
    assert credit_card_policy.tier_for(person(1980, "NL", segment=segment), amount) == expected


def test_payments_eligibility() -> None:
    assert payments_policy.is_eligible(person(1980, "NL"), TODAY)
    assert not payments_policy.is_eligible(person(1980, "PT"), TODAY)
    assert not payments_policy.is_eligible(person(1980, "NL", RiskRating.PROHIBITED), TODAY)
    assert not payments_policy.is_eligible(person(2011, "NL"), TODAY)


@pytest.mark.parametrize(
    ("segment", "amount", "expected"),
    [
        (Segment.PREMIER, Decimal("10000"), ProductTier.GOLD),
        (Segment.BUSINESS, Decimal("10000"), ProductTier.SILVER),
        (Segment.RETAIL, Decimal("2500"), ProductTier.SILVER),
        (Segment.RETAIL, Decimal("2499"), ProductTier.BRONZE),
    ],
)
def test_payments_tiers(segment: Segment, amount: Decimal, expected: ProductTier) -> None:
    assert payments_policy.tier_for(person(1980, "NL", segment=segment), amount) == expected


def test_fraud_eligibility() -> None:
    assert fraud_policy.is_eligible(person(1980, "NL"), TODAY)
    assert not fraud_policy.is_eligible(person(1980, "PT"), TODAY)
    assert not fraud_policy.is_eligible(person(1980, "NL", RiskRating.PROHIBITED), TODAY)


@pytest.mark.parametrize(
    ("segment", "amount", "expected"),
    [
        (Segment.PREMIER, Decimal("20000"), ProductTier.GOLD),
        (Segment.BUSINESS, Decimal("20000"), ProductTier.SILVER),
        (Segment.RETAIL, Decimal("5000"), ProductTier.SILVER),
        (Segment.RETAIL, Decimal("4999"), ProductTier.BRONZE),
    ],
)
def test_fraud_tiers(segment: Segment, amount: Decimal, expected: ProductTier) -> None:
    assert fraud_policy.tier_for(person(1980, "NL", segment=segment), amount) == expected


def test_foreign_exchange_eligibility() -> None:
    assert foreign_exchange_policy.is_eligible(person(1980, "NL"), TODAY)
    assert not foreign_exchange_policy.is_eligible(person(1980, "PT"), TODAY)
    assert not foreign_exchange_policy.is_eligible(person(1980, "NL", RiskRating.PROHIBITED), TODAY)
    assert not foreign_exchange_policy.is_eligible(person(2009, "NL"), TODAY)


@pytest.mark.parametrize(
    ("segment", "amount", "expected"),
    [
        (Segment.PREMIER, Decimal("30000"), ProductTier.GOLD),
        (Segment.BUSINESS, Decimal("30000"), ProductTier.SILVER),
        (Segment.RETAIL, Decimal("7500"), ProductTier.SILVER),
        (Segment.RETAIL, Decimal("7499"), ProductTier.BRONZE),
    ],
)
def test_foreign_exchange_tiers(segment: Segment, amount: Decimal, expected: ProductTier) -> None:
    assert foreign_exchange_policy.tier_for(person(1980, "NL", segment=segment), amount) == expected


def test_compliance_eligibility() -> None:
    assert compliance_policy.is_eligible(person(1980, "NL"), TODAY)
    assert not compliance_policy.is_eligible(person(1980, "PT"), TODAY)
    assert not compliance_policy.is_eligible(person(1980, "NL", RiskRating.PROHIBITED), TODAY)


@pytest.mark.parametrize(
    ("segment", "amount", "expected"),
    [
        (Segment.PREMIER, Decimal("40000"), ProductTier.GOLD),
        (Segment.BUSINESS, Decimal("40000"), ProductTier.SILVER),
        (Segment.RETAIL, Decimal("10000"), ProductTier.SILVER),
        (Segment.RETAIL, Decimal("9999"), ProductTier.BRONZE),
    ],
)
def test_compliance_tiers(segment: Segment, amount: Decimal, expected: ProductTier) -> None:
    assert compliance_policy.tier_for(person(1980, "NL", segment=segment), amount) == expected
