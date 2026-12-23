package calculator_test

import (
	"fmt"
	"slices"
	"testing"

	"example.com/calculator"
)

func evaluate(t *testing.T, session *calculator.Session, expression string) float64 {
	t.Helper()
	value, err := session.Evaluate(expression)
	if err != nil {
		t.Fatalf("%s: %v", expression, err)
	}

	return value
}

func TestKeepsTheLastAnswer(t *testing.T) {
	session := calculator.NewSession()
	wantValue(t, session.Answer(), nil, 0)
	evaluate(t, session, "6 * 7")
	wantValue(t, session.Answer(), nil, 42)
	wantValue(t, evaluate(t, session, "ans + 1"), nil, 43)
}

func TestKeepsVariables(t *testing.T) {
	session := calculator.NewSession()
	wantValue(t, evaluate(t, session, "x = 2 * 3"), nil, 6)
	wantValue(t, evaluate(t, session, "x ^ 2"), nil, 36)
	wantValue(t, evaluate(t, session, "x = x + 1"), nil, 7)
	wantValue(t, evaluate(t, session, "x"), nil, 7)
}

func TestConstantsCannotBeChanged(t *testing.T) {
	for _, name := range []string{"pi", "e", "ans"} {
		t.Run(name, func(t *testing.T) {
			_, err := calculator.NewSession().Evaluate(name + " = 1")
			wantError(t, err, fmt.Sprintf("'%s' cannot be changed", name))
		})
	}
}

func TestAnAssignmentNeedsANameAndAValue(t *testing.T) {
	session := calculator.NewSession()
	_, err := session.Evaluate("1 = 2")
	wantError(t, err, "")
	_, err = session.Evaluate("x =")
	wantError(t, err, "")
}

func TestTheMemoryAddsSubtractsRecallsAndClears(t *testing.T) {
	session := calculator.NewSession()
	evaluate(t, session, "5")
	session.MemoryAdd()
	session.MemoryAdd()
	evaluate(t, session, "3")
	session.MemorySubtract()
	wantValue(t, session.Memory(), nil, 7)
	wantValue(t, session.MemoryRecall(), nil, 7)
	wantValue(t, session.Answer(), nil, 7)
	session.MemoryClear()
	wantValue(t, session.Memory(), nil, 0)
}

func TestKeepsAHistory(t *testing.T) {
	session := calculator.NewSession()
	evaluate(t, session, " 1 + 1 ")
	evaluate(t, session, "y = 5")
	want := []calculator.HistoryEntry{{Expression: "1 + 1", Result: 2}, {Expression: "y = 5", Result: 5}}
	if got := session.History(); !slices.Equal(got, want) {
		t.Errorf("got %v, want %v", got, want)
	}

	session.ClearHistory()
	if got := session.History(); len(got) != 0 {
		t.Errorf("got %v after clearing, want nothing", got)
	}
}

func TestTheHistoryDropsItsOldestLine(t *testing.T) {
	session := calculator.NewSession()
	for i := 1; i <= calculator.HistoryLimit; i++ {
		evaluate(t, session, fmt.Sprint(i))
	}

	if history := session.History(); len(history) != 20 || history[0].Result != 1 {
		t.Fatalf("got %v, want 20 lines from 1", history)
	}

	evaluate(t, session, "21")
	history := session.History()
	if len(history) != 20 || history[0].Result != 2 || history[19].Result != 21 {
		t.Errorf("got %v, want 20 lines from 2 to 21", history)
	}
}
