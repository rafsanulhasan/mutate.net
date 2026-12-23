from decimal import Decimal

import pytest

from bank.domain import currencies
from bank.domain.errors import CurrencyMismatchError
from bank.domain.money import Money


def eur(amount: str) -> Money:
    return Money(Decimal(amount), "EUR")


@pytest.mark.parametrize(("a", "b", "total"), [("10.25", "4.75", "15.00"), ("-3", "3", "0"), ("0.1", "0.2", "0.3")])
def test_adding(a: str, b: str, total: str) -> None:
    assert eur(a) + eur(b) == eur(total)


def test_currencies_do_not_mix() -> None:
    with pytest.raises(CurrencyMismatchError):
        eur("1") + Money(Decimal(1), "USD")
    with pytest.raises(CurrencyMismatchError):
        assert eur("1") > Money(Decimal(1), "USD")


def test_comparisons() -> None:
    one = eur("1")
    two = eur("2")
    assert two > one
    assert one < two
    assert one <= eur("1")
    assert two >= one
    assert not one >= two
    assert one - two == eur("-1")
    assert (one - two).is_negative
    assert abs(one - two) == one


@pytest.mark.parametrize(
    ("amount", "currency", "expected"), [("2.345", "EUR", "2.34"), ("2.355", "EUR", "2.36"), ("123.5", "JPY", "124")]
)
def test_rounding_follows_the_currency(amount: str, currency: str, expected: str) -> None:
    assert Money(Decimal(amount), currency).rounded().amount == Decimal(expected)


def test_text() -> None:
    assert str(eur("1234.5")) == "1,234.50 EUR"


def test_currency_table() -> None:
    assert currencies.is_supported("CHF")
    assert not currencies.is_supported("XYZ")
    assert not currencies.is_supported(None)
    assert currencies.decimal_places("JPY") == 0
    assert currencies.decimal_places("XYZ") == 2
    assert len(currencies.all_codes()) == 6
