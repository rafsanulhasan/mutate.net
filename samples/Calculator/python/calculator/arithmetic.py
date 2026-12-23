"""The operations behind the keys."""

import math

from calculator.errors import CalculatorError

# 170! is the largest factorial a float holds.
LARGEST_FACTORIAL = 170


def divide(left: float, right: float) -> float:
    if right == 0:
        raise CalculatorError("cannot divide by zero")
    return left / right


def modulo(left: float, right: float) -> float:
    """The remainder, with the sign of the divisor."""
    if right == 0:
        raise CalculatorError("cannot divide by zero")
    return left - right * math.floor(left / right)


def power(value: float, exponent: float) -> float:
    if value == 0 and exponent < 0:
        raise CalculatorError("cannot divide by zero")
    try:
        return math.pow(value, exponent)
    except ValueError:
        raise CalculatorError("the power is not a real number") from None
    except OverflowError:
        # As a float multiplication does; math.pow raises instead.
        return math.copysign(math.inf, value) if exponent % 2 == 1 else math.inf


def square_root(value: float) -> float:
    if value < 0:
        raise CalculatorError("the root of a negative number is not real")
    return math.sqrt(value)


def logarithm(value: float, number_base: float) -> float:
    if value <= 0 or number_base <= 0 or number_base == 1:
        raise CalculatorError("the logarithm is not defined")
    return math.log(value) / math.log(number_base)


def factorial(value: float) -> float:
    if value < 0 or value != math.floor(value) or value > LARGEST_FACTORIAL:
        raise CalculatorError(f"the factorial needs a whole number from 0 to {LARGEST_FACTORIAL}")
    result = 1.0
    for i in range(2, int(value) + 1):
        result *= i
    return result


def greatest_common_divisor(left: int, right: int) -> int:
    a = abs(left)
    b = abs(right)
    while b != 0:
        a, b = b, a % b
    return a


def least_common_multiple(left: int, right: int) -> int:
    if left == 0 or right == 0:
        return 0
    return abs(left // greatest_common_divisor(left, right) * right)


def round_to(value: float, digits: int) -> float:
    """Rounds half away from zero."""
    if digits < 0 or digits > 15:
        raise CalculatorError("round to 0 to 15 digits")
    scale = math.pow(10, digits)
    shifted = math.floor(abs(value) * scale + 0.5) / scale
    return -shifted if value < 0 else shifted


def is_prime(value: int) -> bool:
    if value < 2:
        return False
    divisor = 2
    while divisor * divisor <= value:
        if value % divisor == 0:
            return False
        divisor += 1
    return True
