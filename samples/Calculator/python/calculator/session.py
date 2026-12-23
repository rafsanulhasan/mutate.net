"""A calculator as its user sees it."""

import math
from dataclasses import dataclass

from calculator.errors import CalculatorError
from calculator.parser import Parser
from calculator.tokenizer import tokenize
from calculator.tokens import TokenKind

HISTORY_LIMIT = 20


@dataclass(frozen=True)
class HistoryEntry:
    """One line of the history."""

    expression: str
    result: float


class CalculatorSession:
    """Expressions, variables, the last answer, a memory key and a history."""

    def __init__(self) -> None:
        self._variables: dict[str, float] = {"pi": math.pi, "e": math.e, "ans": 0}
        self._history: list[HistoryEntry] = []
        self._memory = 0.0

    @property
    def memory(self) -> float:
        return self._memory

    @property
    def answer(self) -> float:
        return self._variables["ans"]

    @property
    def history(self) -> tuple[HistoryEntry, ...]:
        return tuple(self._history)

    def evaluate(self, expression: str) -> float:
        """Works out "1 + 2", or "x = 1 + 2", which also keeps the result as x."""
        tokens = tokenize(expression)
        assigns = len(tokens) > 2 and tokens[0].kind == TokenKind.NAME and tokens[1].text == "="
        if assigns and _is_reserved(tokens[0].text):
            raise CalculatorError(f"'{tokens[0].text}' cannot be changed")
        result = Parser(tokens[2:] if assigns else tokens, self._variables).evaluate()
        if assigns:
            self._variables[tokens[0].text] = result
        self._variables["ans"] = result
        self._remember(HistoryEntry(expression.strip(), result))
        return result

    def memory_add(self) -> None:
        self._memory += self.answer

    def memory_subtract(self) -> None:
        self._memory -= self.answer

    def memory_clear(self) -> None:
        self._memory = 0.0

    def memory_recall(self) -> float:
        """Makes the memory the last answer."""
        self._variables["ans"] = self._memory
        return self._memory

    def clear_history(self) -> None:
        self._history.clear()

    def _remember(self, entry: HistoryEntry) -> None:
        self._history.append(entry)
        if len(self._history) > HISTORY_LIMIT:
            del self._history[0]


def _is_reserved(name: str) -> bool:
    return name == "pi" or name == "e" or name == "ans"
