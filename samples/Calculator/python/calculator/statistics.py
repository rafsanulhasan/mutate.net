"""Figures over a list of values."""

import math
from collections.abc import Sequence

from calculator.errors import CalculatorError


def total(values: Sequence[float]) -> float:
    result = 0.0
    for value in values:
        result += value
    return result


def mean(values: Sequence[float]) -> float:
    _require_values(values)
    return total(values) / len(values)


def median(values: Sequence[float]) -> float:
    _require_values(values)
    ordered = sorted(values)
    middle = len(ordered) // 2
    return ordered[middle] if len(ordered) % 2 == 1 else (ordered[middle - 1] + ordered[middle]) / 2


def variance(values: Sequence[float]) -> float:
    """The variance of a whole population."""
    average = mean(values)
    result = 0.0
    for value in values:
        result += (value - average) * (value - average)
    return result / len(values)


def standard_deviation(values: Sequence[float]) -> float:
    return math.sqrt(variance(values))


def smallest(values: Sequence[float]) -> float:
    _require_values(values)
    result = values[0]
    for value in values:
        if value < result:
            result = value
    return result


def largest(values: Sequence[float]) -> float:
    _require_values(values)
    result = values[0]
    for value in values:
        if value > result:
            result = value
    return result


def _require_values(values: Sequence[float]) -> None:
    if len(values) == 0:
        raise CalculatorError("at least one value is needed")
