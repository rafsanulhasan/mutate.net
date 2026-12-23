import pytest

from calculator import add, clamp, describe, divide, is_even, power


def test_add():
    assert add(2, 3) == 5


def test_divide():
    assert divide(6, 3) == 2
    with pytest.raises(ZeroDivisionError):
        divide(1, 0)


def test_is_even():
    assert is_even(4)
    assert not is_even(3)


def test_clamp():
    assert clamp(5, 0, 10) == 5
    assert clamp(-1, 0, 10) == 0
    assert clamp(11, 0, 10) == 10


def test_describe():
    assert describe(-2) == "negative"
    assert describe(0) == "zero"
    assert describe(2) == "positive"


def test_power():
    assert power(2, 10) == 1024
