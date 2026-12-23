"""Whole worksheets typed into one calculator, line by line, the way its user does.

They go through the tokenizer, the parser, the functions and the arithmetic together, and check what the user reads
when a line is wrong.
"""

import pytest

from calculator import CalculatorError, CalculatorSession
from calculator.number_bases import format_number, parse_number


@pytest.fixture
def session() -> CalculatorSession:
    return CalculatorSession()


def type_lines(session: CalculatorSession, *lines: str) -> list[float]:
    return [session.evaluate(line) for line in lines]


def mistake(session: CalculatorSession, line: str) -> str:
    with pytest.raises(CalculatorError) as caught:
        session.evaluate(line)
    return str(caught.value)


def test_a_right_triangle(session: CalculatorSession) -> None:
    results = type_lines(
        session, "a = 3", "b = 4", "c = sqrt(a ^ 2 + b ^ 2)", "round(sin(1) ^ 2 + cos(1) ^ 2, 12)", "cos(1)", "c * +-2"
    )
    assert results == [3, 4, 5, 1, 0.5403023058681398, -10]


def test_a_loan_of_1000_over_3_years(session: CalculatorSession) -> None:
    type_lines(
        session,
        "rate = 0.069 / 12",
        "growth = (1 + rate) ^ 36",
        "payment = round(1000 * rate * growth / (growth - 1), 2)",
    )
    assert session.answer == 30.83
    session.memory_add()
    assert session.evaluate("round(payment * 36 - 1000, 2)") == 109.88
    assert session.memory_recall() == 30.83
    assert len(session.history) == 4


def test_circles_and_growth_use_the_constants(session: CalculatorSession) -> None:
    assert type_lines(session, "A = 2", "round(pi * A ^ 2, 2)", "round(e ^ A, 2)") == [2, 12.57, 7.39]


def test_numbers_in_other_bases(session: CalculatorSession) -> None:
    answer = int(session.evaluate("2 ^ 8 - 1"))
    assert format_number(answer, 2) == "11111111"
    assert format_number(answer, 16) == "FF"
    assert parse_number("ff", 16) == session.answer


def test_whole_numbers(session: CalculatorSession) -> None:
    results = type_lines(session, "lcm(0, 0)", "lcm(0, 5)", "lcm(5, 0)", "gcd(0, 7)", "lcm(-4, 6)", "5!")
    assert results == [0, 0, 0, 7, 12, 120]


@pytest.mark.parametrize(
    ("line", "message"),
    [
        ("sqrt(-1)", "the root of a negative number is not real"),
        ("ln(0)", "the logarithm is not defined"),
        ("log(2, 1)", "the logarithm is not defined"),
        ("(-1)!", "the factorial needs a whole number from 0 to 170"),
        ("171!", "the factorial needs a whole number from 0 to 170"),
        ("2.5!", "the factorial needs a whole number from 0 to 170"),
        ("(-8) ^ 0.5", "the power is not a real number"),
        ("round(1, 16)", "round to 0 to 15 digits"),
        ("round(1, -1)", "round to 0 to 15 digits"),
        ("round(1, 2, 3)", "wrong number of arguments for 'round'"),
        ("round()", "wrong number of arguments for 'round'"),
        ("log()", "wrong number of arguments for 'log'"),
        ("lcm(1)", "wrong number of arguments for 'lcm'"),
        ("lcm(1, 2, 3)", "wrong number of arguments for 'lcm'"),
        ("gcd(1, 2, 3)", "wrong number of arguments for 'gcd'"),
        ("mean()", "at least one value is needed"),
        ("min()", "at least one value is needed"),
        ("max()", "at least one value is needed"),
        ("median()", "at least one value is needed"),
        ("stdev()", "at least one value is needed"),
        ("1.2.3", "'1.2.3' is not a number"),
        ("2 $ 3", "unexpected '$' at 2"),
    ],
)
def test_a_mistake_is_explained_and_leaves_the_worksheet_as_it_was(
    session: CalculatorSession, line: str, message: str
) -> None:
    session.evaluate("x = 5")
    assert mistake(session, line) == message
    mistake(session, "x = " + line)
    assert session.answer == 5
    assert session.evaluate("x") == 5
    assert [h.expression for h in session.history] == ["x = 5", "x"]
