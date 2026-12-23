"""The functions an expression can call, by name."""

import math
from collections.abc import Sequence

from calculator import arithmetic, statistics
from calculator.errors import CalculatorError


def call(name: str, arguments: Sequence[float]) -> float:
    match name:
        case "sqrt":
            return arithmetic.square_root(_single(name, arguments))
        case "abs":
            return abs(_single(name, arguments))
        case "sin":
            return math.sin(_single(name, arguments))
        case "cos":
            return math.cos(_single(name, arguments))
        case "tan":
            return math.tan(_single(name, arguments))
        case "ln":
            return arithmetic.logarithm(_single(name, arguments), math.e)
        case "log":
            _require_count(name, arguments, 1, 2)
            return arithmetic.logarithm(arguments[0], arguments[1] if len(arguments) == 2 else 10)
        case "round":
            _require_count(name, arguments, 1, 2)
            return arithmetic.round_to(arguments[0], int(arguments[1]) if len(arguments) == 2 else 0)
        case "gcd":
            _require_count(name, arguments, 2, 2)
            return float(arithmetic.greatest_common_divisor(int(arguments[0]), int(arguments[1])))
        case "lcm":
            _require_count(name, arguments, 2, 2)
            return float(arithmetic.least_common_multiple(int(arguments[0]), int(arguments[1])))
        case "sum":
            return statistics.total(arguments)
        case "mean":
            return statistics.mean(arguments)
        case "median":
            return statistics.median(arguments)
        case "stdev":
            return statistics.standard_deviation(arguments)
        case "min":
            return statistics.smallest(arguments)
        case "max":
            return statistics.largest(arguments)
        case _:
            raise CalculatorError(f"unknown function '{name}'")


def _single(name: str, arguments: Sequence[float]) -> float:
    _require_count(name, arguments, 1, 1)
    return arguments[0]


def _require_count(name: str, arguments: Sequence[float], least: int, most: int) -> None:
    if len(arguments) < least or len(arguments) > most:
        raise CalculatorError(f"wrong number of arguments for '{name}'")
