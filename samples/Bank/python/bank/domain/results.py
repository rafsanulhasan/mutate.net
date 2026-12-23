"""Outcomes that can fail on business rules."""

from __future__ import annotations

from collections.abc import Callable
from dataclasses import dataclass
from typing import Any, Generic, TypeVar

T = TypeVar("T")
TOut = TypeVar("TOut")


@dataclass(frozen=True)
class Error:
    """A validation or business error, by code."""

    code: str
    message: str

    @staticmethod
    def not_found(what: str) -> Error:
        return Error(f"{what}.notFound", f"{what} was not found.")


class Result(Generic[T]):
    """The outcome of an operation that can fail on business rules; build one with ok or fail."""

    def __init__(self, value: Any, errors: tuple[Error, ...]) -> None:
        # None after a failure: check is_success first.
        self.value: T = value
        self.errors = errors

    @property
    def is_success(self) -> bool:
        return len(self.errors) == 0

    @staticmethod
    def ok(value: TOut) -> Result[TOut]:
        return Result(value, ())

    @staticmethod
    def fail(*errors: Error) -> Result[Any]:
        return Result(None, errors)

    def map(self, convert: Callable[[T], TOut]) -> Result[TOut]:
        return Result.ok(convert(self.value)) if self.is_success else Result.fail(*self.errors)

    def has_error(self, code: str) -> bool:
        return any(e.code == code for e in self.errors)
