import pytest

from calculator import CalculatorError, statistics


def test_sums_and_averages() -> None:
    assert statistics.total([1, 2, 3, 4]) == 10
    assert statistics.total([]) == 0
    assert statistics.mean([1, 2, 3, 4]) == 2.5


def test_the_median_is_the_middle_or_the_mean_of_the_two_middle_values() -> None:
    assert statistics.median([5, 3, 1]) == 3
    assert statistics.median([9, 1, 3, 5]) == 4


def test_measures_spread() -> None:
    assert statistics.variance([2, 4, 4, 4, 5, 5, 7, 9]) == 4
    assert statistics.standard_deviation([2, 4, 4, 4, 5, 5, 7, 9]) == 2


def test_finds_the_ends() -> None:
    assert statistics.smallest([2, -1, 4]) == -1
    assert statistics.largest([2, 4, -1]) == 4


def test_needs_values() -> None:
    with pytest.raises(CalculatorError):
        statistics.mean([])
    with pytest.raises(CalculatorError):
        statistics.median([])
    with pytest.raises(CalculatorError):
        statistics.variance([])
    with pytest.raises(CalculatorError):
        statistics.smallest([])
    with pytest.raises(CalculatorError):
        statistics.largest([])
