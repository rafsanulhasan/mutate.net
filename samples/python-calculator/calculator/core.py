"""Arithmetic on numbers."""


def add(a, b):
    return a + b


def divide(a, b):
    if b == 0:
        raise ZeroDivisionError("cannot divide by zero")
    return a / b


def is_even(value):
    return value % 2 == 0


def clamp(value, low, high):
    if value < low:
        return low
    if value > high:
        return high
    return value


def describe(value):
    if value < 0:
        return "negative"
    if value == 0:
        return "zero"
    return "positive"


def negate(value):
    return -value


def power(value, exponent):
    result = 1
    i = 0
    while i < exponent:
        result *= value
        i += 1
    return result
