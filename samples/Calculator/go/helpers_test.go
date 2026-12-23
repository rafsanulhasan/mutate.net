package calculator_test

import (
	"errors"
	"math"
	"testing"

	"example.com/calculator"
)

// closeTo compares to 12 decimals.
func closeTo(got, want float64) bool {
	return math.Abs(got-want) < 1e-12
}

func wantValue(t *testing.T, got float64, err error, want float64) {
	t.Helper()
	if err != nil {
		t.Fatalf("unexpected error: %v", err)
	}

	if got != want {
		t.Errorf("got %v, want %v", got, want)
	}
}

// wantError checks for a calculator error, and its message unless that is empty.
func wantError(t *testing.T, err error, message string) {
	t.Helper()
	var calcErr *calculator.Error
	if !errors.As(err, &calcErr) {
		t.Fatalf("got error %v, want a calculator error", err)
	}

	if message != "" && calcErr.Message != message {
		t.Errorf("got message %q, want %q", calcErr.Message, message)
	}
}

func evaluate(t *testing.T, session *calculator.Session, expression string) float64 {
	t.Helper()
	value, err := session.Evaluate(expression)
	if err != nil {
		t.Fatalf("%s: %v", expression, err)
	}

	return value
}
