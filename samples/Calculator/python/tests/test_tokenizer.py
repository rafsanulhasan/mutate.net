import pytest

from calculator import CalculatorError
from calculator.tokenizer import tokenize
from calculator.tokens import Token, TokenKind


@pytest.mark.parametrize(
    ("text", "value"),
    [("7", 7), ("12.5", 12.5), (".5", 0.5), ("2e3", 2000), ("25e-1", 2.5), ("1e+2", 100), ("90", 90)],
)
def test_reads_a_number(text: str, value: float) -> None:
    tokens = tokenize(text)

    assert len(tokens) == 2
    assert tokens[0] == Token(TokenKind.NUMBER, text, value, 0)
    assert tokens[1] == Token(TokenKind.END, "", 0, len(text))


def test_splits_names_numbers_and_symbols() -> None:
    tokens = tokenize("x_1 +\t2*Zz(a9)")

    assert [t.text for t in tokens] == ["x_1", "+", "2", "*", "Zz", "(", "a9", ")", ""]
    assert [t.position for t in tokens] == [0, 4, 6, 7, 8, 10, 11, 13, 14]
    assert tokens[0].kind == TokenKind.NAME
    assert tokens[1].kind == TokenKind.SYMBOL


def test_an_e_without_digits_is_a_name() -> None:
    assert [t.text for t in tokenize("2e")] == ["2", "e", ""]
    assert [t.text for t in tokenize("2e+")] == ["2", "e", "+", ""]


@pytest.mark.parametrize(
    ("text", "message"),
    [
        ("1.2.3", "'1.2.3' is not a number"),
        (".", "'.' is not a number"),
        ("1 # 2", "unexpected '#' at 2"),
    ],
)
def test_rejects_what_it_does_not_know(text: str, message: str) -> None:
    with pytest.raises(CalculatorError) as caught:
        tokenize(text)
    assert str(caught.value) == message
