"""Builds and checks account numbers in IBAN form."""


def create(country: str, bank: str, number: int) -> str:
    bban = bank.upper() + f"{number:010d}"
    check = 98 - _mod97(bban + country.upper() + "00")
    return f"{country.upper()}{check:02d}{bban}"


def is_valid(iban: str | None) -> bool:
    if iban is None or not iban.strip():
        return False
    compact = iban.replace(" ", "").upper()
    if len(compact) < 15 or len(compact) > 34:
        return False
    if not all(c.isalpha() or c.isdecimal() for c in compact):
        return False
    return _mod97(compact[4:] + compact[:4]) == 1


def _mod97(text: str) -> int:
    digits = "".join(str(ord(c) - ord("A") + 10) if c.isalpha() else c for c in text)
    return int(digits) % 97
