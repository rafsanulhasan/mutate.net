"""Amounts and rates as text, rounded half away from zero."""

from decimal import ROUND_HALF_UP, Decimal


def grouped(value: Decimal, places: int = 2) -> str:
    """1234.5 as "1,234.50"."""
    return f"{_rounded(value, places):,f}"


def fixed(value: Decimal, places: int = 2) -> str:
    """1234.5 as "1234.50"."""
    return f"{_rounded(value, places):f}"


def percent(value: Decimal) -> str:
    """0.0425 as "4.25 %"."""
    return f"{grouped(value * 100)} %"


def _rounded(value: Decimal, places: int) -> Decimal:
    return value.quantize(Decimal(1).scaleb(-places), ROUND_HALF_UP)
