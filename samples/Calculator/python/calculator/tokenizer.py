"""Splits an expression into numbers, names and symbols."""

from calculator.errors import CalculatorError
from calculator.tokens import Token, TokenKind

_SYMBOLS = "+-*/%^!(),="


def tokenize(text: str) -> list[Token]:
    tokens: list[Token] = []
    position = 0
    while position < len(text):
        c = text[position]
        if c == " " or c == "\t":
            position += 1
        elif _is_digit(c) or c == ".":
            end = _number_end(text, position)
            number = text[position:end]
            try:
                value = float(number)
            except ValueError:
                raise CalculatorError(f"'{number}' is not a number") from None
            tokens.append(Token(TokenKind.NUMBER, number, value, position))
            position = end
        elif _is_letter(c):
            end = position + 1
            while end < len(text) and (_is_letter(text[end]) or _is_digit(text[end])):
                end += 1
            tokens.append(Token(TokenKind.NAME, text[position:end], 0, position))
            position = end
        elif c in _SYMBOLS:
            tokens.append(Token(TokenKind.SYMBOL, c, 0, position))
            position += 1
        else:
            raise CalculatorError(f"unexpected '{c}' at {position}")
    tokens.append(Token(TokenKind.END, "", 0, len(text)))
    return tokens


def _number_end(text: str, start: int) -> int:
    """The end of digits, an optional fraction and an optional exponent ("12.5e-3")."""
    end = start
    while end < len(text) and (_is_digit(text[end]) or text[end] == "."):
        end += 1
    if end < len(text) and text[end] == "e":
        digits = end + 1
        if digits < len(text) and (text[digits] == "+" or text[digits] == "-"):
            digits += 1
        if digits < len(text) and _is_digit(text[digits]):
            end = digits
            while end < len(text) and _is_digit(text[end]):
                end += 1
    return end


def _is_digit(c: str) -> bool:
    return "0" <= c <= "9"


def _is_letter(c: str) -> bool:
    return "a" <= c <= "z" or "A" <= c <= "Z" or c == "_"
