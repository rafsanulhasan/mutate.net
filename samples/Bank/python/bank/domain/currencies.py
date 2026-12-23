"""The currencies the bank holds accounts in."""

from collections.abc import Collection

_PLACES = {
    "EUR": 2,
    "USD": 2,
    "GBP": 2,
    "CHF": 2,
    "JPY": 0,
    "SEK": 2,
}

DEFAULT = "EUR"


def is_supported(code: str | None) -> bool:
    return code in _PLACES


def decimal_places(code: str) -> int:
    return _PLACES.get(code, 2)


def all_codes() -> Collection[str]:
    return _PLACES.keys()
