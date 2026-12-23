from datetime import date
from decimal import Decimal
from uuid import uuid4

import pytest
from bank_fixture import BankFixture

from bank.application.customers.service import RegisterCustomer, initial_risk
from bank.domain.customers import RiskRating, Segment


@pytest.mark.parametrize(
    ("country", "segment", "income", "expected"),
    [
        ("NL", Segment.RETAIL, Decimal(4000), RiskRating.LOW),
        ("NL", Segment.BUSINESS, Decimal(4000), RiskRating.MEDIUM),
        ("PT", Segment.RETAIL, Decimal(4000), RiskRating.MEDIUM),
        ("PT", Segment.BUSINESS, Decimal(0), RiskRating.HIGH),
        ("DE", Segment.RETAIL, Decimal(60_000), RiskRating.MEDIUM),
        ("LU", Segment.PREMIER, Decimal(0), RiskRating.MEDIUM),
    ],
)
def test_initial_risk_adds_up_points(country: str, segment: Segment, income: Decimal, expected: RiskRating) -> None:
    assert initial_risk(RegisterCustomer("A", date(1980, 1, 1), country, segment, income)) == expected


@pytest.mark.parametrize(
    ("name", "country", "code"),
    [("", "NL", "name.required"), ("Ann", "nl", "country.format"), ("Ann", "XX", "country.sanctioned")],
)
def test_invalid_registrations_are_refused(seeded: BankFixture, name: str, country: str, code: str) -> None:
    result = seeded.bank.customer_service.register(
        RegisterCustomer(name, date(1990, 1, 1), country, Segment.RETAIL, Decimal(1000))
    )
    assert result.has_error(code)


def test_a_birth_date_in_the_future_is_refused(seeded: BankFixture) -> None:
    result = seeded.bank.customer_service.register(
        RegisterCustomer("Ann", date(2027, 1, 1), "NL", Segment.RETAIL, Decimal(1000))
    )
    assert result.has_error("dob.future")


def test_registration_trims_the_name_and_stores_the_customer(seeded: BankFixture) -> None:
    result = seeded.bank.customer_service.register(
        RegisterCustomer("  Ann Smit ", date(1990, 1, 1), "NL", Segment.RETAIL, Decimal(1000))
    )
    assert result.value.name == "Ann Smit"
    assert seeded.bank.customers.get(result.value.id) is not None


def test_risk_review_raises_the_rating_of_deeply_overdrawn_customers(seeded: BankFixture) -> None:
    customer = seeded.new_customer(income=Decimal(100))
    accounts = seeded.bank.account_service
    account = accounts.open(customer.id, "CUR", "EUR", Decimal(1000)).value
    accounts.withdraw(account.id, Decimal(400), "x")
    assert seeded.bank.customer_service.review_risk(customer.id).value.risk == RiskRating.MEDIUM


def test_risk_review_lowers_medium_customers_in_good_standing(seeded: BankFixture) -> None:
    customer = seeded.new_customer(segment=Segment.BUSINESS)
    assert customer.risk == RiskRating.MEDIUM
    accounts = seeded.bank.account_service
    accounts.open(customer.id, "CUR", "EUR")
    accounts.open(customer.id, "SAV", "EUR")
    assert seeded.bank.customer_service.review_risk(customer.id).value.risk == RiskRating.LOW
    assert seeded.bank.customer_service.review_risk(uuid4()).has_error("customer.notFound")
