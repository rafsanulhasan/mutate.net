"""The pieces of an expression."""

from dataclasses import dataclass
from enum import Enum, auto


class TokenKind(Enum):
    NUMBER = auto()
    NAME = auto()
    SYMBOL = auto()
    END = auto()


@dataclass(frozen=True)
class Token:
    """One piece of an expression, and where it starts."""

    kind: TokenKind
    text: str
    value: float
    position: int
