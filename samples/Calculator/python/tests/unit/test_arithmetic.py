import math

import pytest

from calculator import CalculatorError, arithmetic


def test_divides() -> None:
    assert arithmetic.divide(5, 2) == 2.5
    with pytest.raises(CalculatorError) as caught:
        arithmetic.divide(5, 0)
    assert str(caught.value) == "cannot divide by zero"


def test_the_remainder_has_the_sign_of_the_divisor() -> None:
    assert arithmetic.modulo(7, 3) == 1
    assert arithmetic.modulo(7, -3) == -2
    with pytest.raises(CalculatorError):
        arithmetic.modulo(7, 0)


def test_raises_to_a_power() -> None:
    assert arithmetic.power(2, 10) == 1024
    assert arithmetic.power(0, 2) == 0
    assert arithmetic.power(0, 0) == 1
    with pytest.raises(CalculatorError) as caught:
        arithmetic.power(0, -1)
    assert str(caught.value) == "cannot divide by zero"
    with pytest.raises(CalculatorError) as caught:
        arithmetic.power(-8, 0.5)
    assert str(caught.value) == "the power is not a real number"


def test_takes_roots() -> None:
    assert arithmetic.square_root(9) == 3
    assert arithmetic.square_root(0) == 0
    with pytest.raises(CalculatorError):
        arithmetic.square_root(-1)


def test_takes_logarithms() -> None:
    assert arithmetic.logarithm(32, 2) == pytest.approx(5, rel=0, abs=5e-13)
    assert arithmetic.logarithm(2, 0.5) == pytest.approx(-1, rel=0, abs=5e-13)


@pytest.mark.parametrize(("value", "number_base"), [(0, 10), (-1, 10), (5, 0), (5, -2), (5, 1)])
def test_some_logarithms_are_not_defined(value: float, number_base: float) -> None:
    with pytest.raises(CalculatorError):
        arithmetic.logarithm(value, number_base)


@pytest.mark.parametrize(("value", "expected"), [(0, 1), (1, 1), (5, 120), (10, 3628800)])
def test_takes_factorials(value: float, expected: float) -> None:
    assert arithmetic.factorial(value) == expected


def test_the_factorial_needs_a_whole_number_in_range() -> None:
    assert math.isfinite(arithmetic.factorial(170))
    with pytest.raises(CalculatorError):
        arithmetic.factorial(171)
    with pytest.raises(CalculatorError):
        arithmetic.factorial(-1)
    with pytest.raises(CalculatorError):
        arithmetic.factorial(2.5)


@pytest.mark.parametrize(
    ("left", "right", "expected"),
    [(12, 18, 6), (-12, 18, 6), (17, 5, 1), (0, 4, 4), (4, 0, 4)],
)
def test_finds_the_greatest_common_divisor(left: int, right: int, expected: int) -> None:
    assert arithmetic.greatest_common_divisor(left, right) == expected


@pytest.mark.parametrize(("left", "right", "expected"), [(4, 6, 12), (-4, 6, 12), (0, 6, 0), (6, 0, 0)])
def test_finds_the_least_common_multiple(left: int, right: int, expected: int) -> None:
    assert arithmetic.least_common_multiple(left, right) == expected


@pytest.mark.parametrize(
    ("value", "digits", "expected"),
    [(2.5, 0, 3), (-2.5, 0, -3), (2.4, 0, 2), (1.25, 1, 1.3), (1234.5678, 2, 1234.57), (0, 3, 0)],
)
def test_rounds_half_away_from_zero(value: float, digits: int, expected: float) -> None:
    assert arithmetic.round_to(value, digits) == pytest.approx(expected, rel=0, abs=5e-13)


def test_rounds_to_0_to_15_digits() -> None:
    assert arithmetic.round_to(1, 15) == 1
    with pytest.raises(CalculatorError):
        arithmetic.round_to(1, -1)
    with pytest.raises(CalculatorError):
        arithmetic.round_to(1, 16)


@pytest.mark.parametrize(
    ("value", "expected"),
    [(-3, False), (1, False), (2, True), (3, True), (4, False), (9, False), (97, True)],
)
def test_knows_primes(value: int, expected: bool) -> None:
    assert arithmetic.is_prime(value) is expected
