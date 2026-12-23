import math

import pytest

from calculator import CalculatorError
from calculator.parser import Parser
from calculator.tokenizer import tokenize

CONSTANTS = {"pi": math.pi, "e": math.e}


def evaluate(expression: str) -> float:
    return Parser(tokenize(expression), CONSTANTS).evaluate()


@pytest.mark.parametrize(
    ("expression", "expected"),
    [
        ("1 + 2", 3),
        ("7 - 2 - 1", 4),
        ("2 + 3 * 4", 14),
        ("(2 + 3) * 4", 20),
        ("12 / 4 / 3", 1),
        ("7 % 4", 3),
        ("-7 % 4", 1),
        ("-3 + 5", 2),
        ("+3", 3),
        ("--3", 3),
        ("2 ^ 3 ^ 2", 512),
        ("-2 ^ 2", -4),
        ("2 ^ -1", 0.5),
        ("3! + 1", 7),
        ("3!!", 720),
        ("2 * pi", 6.283185307179586),
    ],
)
def test_evaluates(expression: str, expected: float) -> None:
    assert evaluate(expression) == pytest.approx(expected, rel=0, abs=5e-13)


@pytest.mark.parametrize(
    ("expression", "expected"),
    [
        ("sqrt(16)", 4),
        ("abs(-3)", 3),
        ("sin(0)", 0),
        ("cos(0)", 1),
        ("tan(0)", 0),
        ("sin(1)", 0.8414709848078965),
        ("tan(1)", 1.5574077246549023),
        ("ln(e)", 1),
        ("log(1000)", 3),
        ("log(8, 2)", 3),
        ("round(2.5)", 3),
        ("round(2.345, 1)", 2.3),
        ("gcd(12, 18)", 6),
        ("lcm(4, 6)", 12),
        ("sum()", 0),
        ("sum(1, 2, 3)", 6),
        ("mean(1, 2, 6)", 3),
        ("median(5, 1, 3)", 3),
        ("stdev(2, 4, 4, 4, 5, 5, 7, 9)", 2),
        ("min(3, 1, 2)", 1),
        ("max(1, 3, 2)", 3),
    ],
)
def test_calls_functions(expression: str, expected: float) -> None:
    assert evaluate(expression) == pytest.approx(expected, rel=0, abs=5e-13)


@pytest.mark.parametrize(
    ("expression", "message"),
    [
        ("", "the expression is not complete"),
        ("1 +", "the expression is not complete"),
        ("1 2", "unexpected '2' at 2"),
        ("* 2", "unexpected '*' at 0"),
        ("(1 + 2", "expected ')' at 6"),
        ("sum(1, 2", "expected ')' at 8"),
        ("nope", "unknown name 'nope'"),
        ("nope(1)", "unknown function 'nope'"),
        ("sqrt(1, 2)", "wrong number of arguments for 'sqrt'"),
        ("sqrt()", "wrong number of arguments for 'sqrt'"),
        ("log(1, 2, 3)", "wrong number of arguments for 'log'"),
        ("gcd(1)", "wrong number of arguments for 'gcd'"),
        ("1 / 0", "cannot divide by zero"),
        ("1 % 0", "cannot divide by zero"),
    ],
)
def test_explains_what_is_wrong(expression: str, message: str) -> None:
    with pytest.raises(CalculatorError) as caught:
        evaluate(expression)
    assert str(caught.value) == message
