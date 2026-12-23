"""Whole numbers in base 2 to 36."""

from calculator.errors import CalculatorError

_DIGITS = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ"


def format_number(value: int, number_base: int) -> str:
    _require_base(number_base)
    if value == 0:
        return "0"
    text = ""
    rest = abs(value)
    while rest > 0:
        text = _DIGITS[rest % number_base] + text
        rest //= number_base
    return "-" + text if value < 0 else text


def parse_number(text: str, number_base: int) -> int:
    _require_base(number_base)
    negative = text.startswith("-")
    digits = text[1:] if negative else text
    if len(digits) == 0:
        raise CalculatorError("a number needs digits")
    value = 0
    for c in digits.upper():
        digit = _DIGITS.find(c)
        if digit < 0 or digit >= number_base:
            raise CalculatorError(f"'{c}' is not a digit in base {number_base}")
        value = value * number_base + digit
    return -value if negative else value


def _require_base(number_base: int) -> None:
    if number_base < 2 or number_base > 36:
        raise CalculatorError("the base must be 2 to 36")
