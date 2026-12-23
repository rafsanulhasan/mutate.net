from datetime import date
from decimal import Decimal
from uuid import uuid4

import pytest

from bank.domain import iban
from bank.domain.customers import Customer, RiskRating, Segment
from bank.domain.results import Error, Result


@pytest.mark.parametrize(
    ("year", "month", "day", "age"), [(2000, 6, 15, 26), (2000, 6, 16, 25), (2008, 6, 15, 18), (2008, 6, 16, 17)]
)
def test_age_counts_full_years(year: int, month: int, day: int, age: int) -> None:
    customer = Customer(uuid4(), "A", date(year, month, day), "NL", RiskRating.LOW, Segment.RETAIL, Decimal(0))
    assert customer.age_on(date(2026, 6, 15)) == age
    assert customer.is_adult_on(date(2026, 6, 15)) is (age >= 18)


def test_business_customers_are_labelled() -> None:
    customer = Customer(uuid4(), "Acme", date(2000, 1, 1), "NL", RiskRating.LOW, Segment.BUSINESS, Decimal(0))
    assert customer.display_name == "Acme (business)"


@pytest.mark.parametrize(("country", "bank", "number"), [("NL", "ABNA", 417164300), ("DE", "DEUT", 123456789)])
def test_iban_round_trip(country: str, bank: str, number: int) -> None:
    created = iban.create(country, bank, number)
    assert created.startswith(country)
    assert iban.is_valid(created)
    assert not iban.is_valid(created[:-1] + ("1" if created[-1] == "0" else "0"))


@pytest.mark.parametrize("text", [None, "", "NL12", "NL91 ABNA 0417 1643 0!"])
def test_invalid_ibans(text: str | None) -> None:
    assert not iban.is_valid(text)


def test_results_carry_errors() -> None:
    ok: Result[int] = Result.ok(2)
    assert ok.map(lambda v: v * 2).value == 4
    failed: Result[int] = Result.fail(Error.not_found("thing"))
    assert failed.map(lambda v: v * 2).has_error("thing.notFound")
    assert not failed.is_success
