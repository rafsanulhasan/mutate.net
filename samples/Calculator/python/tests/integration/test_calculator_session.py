import pytest

from calculator import CalculatorError, CalculatorSession, HistoryEntry
from calculator.session import HISTORY_LIMIT


@pytest.fixture
def session() -> CalculatorSession:
    return CalculatorSession()


def test_keeps_the_last_answer(session: CalculatorSession) -> None:
    assert session.answer == 0
    session.evaluate("6 * 7")
    assert session.answer == 42
    assert session.evaluate("ans + 1") == 43


def test_keeps_variables(session: CalculatorSession) -> None:
    assert session.evaluate("x = 2 * 3") == 6
    assert session.evaluate("x ^ 2") == 36
    assert session.evaluate("x = x + 1") == 7
    assert session.evaluate("x") == 7


@pytest.mark.parametrize("name", ["pi", "e", "ans"])
def test_constants_cannot_be_changed(session: CalculatorSession, name: str) -> None:
    with pytest.raises(CalculatorError) as caught:
        session.evaluate(f"{name} = 1")
    assert str(caught.value) == f"'{name}' cannot be changed"


def test_an_assignment_needs_a_name_and_a_value(session: CalculatorSession) -> None:
    with pytest.raises(CalculatorError):
        session.evaluate("1 = 2")
    with pytest.raises(CalculatorError):
        session.evaluate("x =")


def test_the_memory_adds_subtracts_recalls_and_clears(session: CalculatorSession) -> None:
    session.evaluate("5")
    session.memory_add()
    session.memory_add()
    session.evaluate("3")
    session.memory_subtract()
    assert session.memory == 7
    assert session.memory_recall() == 7
    assert session.answer == 7
    session.memory_clear()
    assert session.memory == 0


def test_keeps_a_history(session: CalculatorSession) -> None:
    session.evaluate(" 1 + 1 ")
    session.evaluate("y = 5")
    assert session.history == (HistoryEntry("1 + 1", 2), HistoryEntry("y = 5", 5))
    session.clear_history()
    assert not session.history


def test_the_history_drops_its_oldest_line(session: CalculatorSession) -> None:
    for i in range(1, HISTORY_LIMIT + 1):
        session.evaluate(f"{i}")

    assert len(session.history) == 20
    assert session.history[0].result == 1
    session.evaluate("21")
    assert len(session.history) == 20
    assert session.history[0].result == 2
    assert session.history[19].result == 21
