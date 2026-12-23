"""Works out an expression by recursive descent."""

from collections.abc import Mapping, Sequence

from calculator import arithmetic, functions
from calculator.errors import CalculatorError
from calculator.tokens import Token, TokenKind


class Parser:
    """From loose to tight: + and -, then * / %, then a sign, then ^ (right to left), then !."""

    def __init__(self, tokens: Sequence[Token], variables: Mapping[str, float]) -> None:
        self._tokens = tokens
        self._variables = variables
        self._next = 0

    def evaluate(self) -> float:
        value = self._sum()
        if self._current.kind != TokenKind.END:
            raise CalculatorError(f"unexpected '{self._current.text}' at {self._current.position}")
        return value

    @property
    def _current(self) -> Token:
        return self._tokens[self._next]

    def _sum(self) -> float:
        value = self._product()
        while True:
            if self._accept("+"):
                value += self._product()
            elif self._accept("-"):
                value -= self._product()
            else:
                return value

    def _product(self) -> float:
        value = self._signed()
        while True:
            if self._accept("*"):
                value *= self._signed()
            elif self._accept("/"):
                value = arithmetic.divide(value, self._signed())
            elif self._accept("%"):
                value = arithmetic.modulo(value, self._signed())
            else:
                return value

    def _signed(self) -> float:
        if self._accept("-"):
            return -self._signed()
        if self._accept("+"):
            return self._signed()
        return self._power()

    def _power(self) -> float:
        value = self._postfix()
        return arithmetic.power(value, self._signed()) if self._accept("^") else value

    def _postfix(self) -> float:
        value = self._primary()
        while self._accept("!"):
            value = arithmetic.factorial(value)
        return value

    def _primary(self) -> float:
        token = self._current
        if token.kind == TokenKind.NUMBER:
            self._next += 1
            return token.value
        if token.kind == TokenKind.NAME:
            self._next += 1
            return functions.call(token.text, self._arguments()) if self._accept("(") else self._variable(token.text)
        if self._accept("("):
            value = self._sum()
            self._expect(")")
            return value
        raise CalculatorError(
            "the expression is not complete"
            if token.kind == TokenKind.END
            else f"unexpected '{token.text}' at {token.position}"
        )

    def _arguments(self) -> list[float]:
        if self._accept(")"):
            return []
        arguments = [self._sum()]
        while self._accept(","):
            arguments.append(self._sum())
        self._expect(")")
        return arguments

    def _variable(self, name: str) -> float:
        if name not in self._variables:
            raise CalculatorError(f"unknown name '{name}'")
        return self._variables[name]

    def _accept(self, symbol: str) -> bool:
        if self._current.kind == TokenKind.SYMBOL and self._current.text == symbol:
            self._next += 1
            return True
        return False

    def _expect(self, symbol: str) -> None:
        if not self._accept(symbol):
            raise CalculatorError(f"expected '{symbol}' at {self._current.position}")
