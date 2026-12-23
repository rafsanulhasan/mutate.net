import pytest

from calculator import CalculatorError
from calculator.number_bases import format_number, parse_number


@pytest.mark.parametrize(
    ("value", "number_base", "text"),
    [(10, 2, "1010"), (255, 16, "FF"), (-255, 16, "-FF"), (35, 36, "Z"), (0, 2, "0")],
)
def test_formats_and_parses(value: int, number_base: int, text: str) -> None:
    assert format_number(value, number_base) == text
    assert parse_number(text, number_base) == value


def test_parses_lower_case() -> None:
    assert parse_number("ff", 16) == 255


@pytest.mark.parametrize(
    ("text", "number_base", "message"),
    [
        ("", 10, "a number needs digits"),
        ("-", 10, "a number needs digits"),
        ("12", 2, "'2' is not a digit in base 2"),
        ("1?", 10, "'?' is not a digit in base 10"),
        ("1", 1, "the base must be 2 to 36"),
        ("1", 37, "the base must be 2 to 36"),
    ],
)
def test_rejects_other_text(text: str, number_base: int, message: str) -> None:
    with pytest.raises(CalculatorError) as caught:
        parse_number(text, number_base)
    assert str(caught.value) == message


def test_formats_in_base_2_to_36_only() -> None:
    with pytest.raises(CalculatorError):
        format_number(1, 1)
    with pytest.raises(CalculatorError):
        format_number(1, 37)
