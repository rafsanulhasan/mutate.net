package calculator_test

import (
	"slices"
	"testing"

	"example.com/calculator"
)

// Whole worksheets typed into one calculator, line by line, the way its user does. They go through the tokenizer, the
// parser, the functions and the arithmetic together, and check what the user reads when a line is wrong.

func typeLines(t *testing.T, session *calculator.Session, lines ...string) []float64 {
	t.Helper()
	results := make([]float64, len(lines))
	for i, line := range lines {
		results[i] = evaluate(t, session, line)
	}

	return results
}

func wantResults(t *testing.T, got []float64, want ...float64) {
	t.Helper()
	if !slices.Equal(got, want) {
		t.Errorf("got %v, want %v", got, want)
	}
}

func TestARightTriangle(t *testing.T) {
	got := typeLines(t, calculator.NewSession(), "a = 3", "b = 4", "c = sqrt(a ^ 2 + b ^ 2)", "round(sin(1) ^ 2 + cos(1) ^ 2, 12)", "cos(1)", "c * +-2")
	wantResults(t, got, 3, 4, 5, 1, 0.5403023058681398, -10)
}

func TestALoanOf1000Over3Years(t *testing.T) {
	session := calculator.NewSession()
	typeLines(t, session, "rate = 0.069 / 12", "growth = (1 + rate) ^ 36", "payment = round(1000 * rate * growth / (growth - 1), 2)")
	wantValue(t, session.Answer(), nil, 30.83)
	session.MemoryAdd()
	wantValue(t, evaluate(t, session, "round(payment * 36 - 1000, 2)"), nil, 109.88)
	wantValue(t, session.MemoryRecall(), nil, 30.83)
	if got := session.History(); len(got) != 4 {
		t.Errorf("got %d lines of history, want 4", len(got))
	}
}

func TestCirclesAndGrowthUseTheConstants(t *testing.T) {
	got := typeLines(t, calculator.NewSession(), "A = 2", "round(pi * A ^ 2, 2)", "round(e ^ A, 2)")
	wantResults(t, got, 2, 12.57, 7.39)
}

func TestNumbersInOtherBases(t *testing.T) {
	session := calculator.NewSession()
	answer := int64(evaluate(t, session, "2 ^ 8 - 1"))
	if text, err := calculator.FormatBase(answer, 2); err != nil || text != "11111111" {
		t.Errorf("got %q, %v in base 2, want 11111111", text, err)
	}

	if text, err := calculator.FormatBase(answer, 16); err != nil || text != "FF" {
		t.Errorf("got %q, %v in base 16, want FF", text, err)
	}

	value, err := calculator.ParseBase("ff", 16)
	wantValue(t, float64(value), err, session.Answer())
}

func TestWholeNumbers(t *testing.T) {
	got := typeLines(t, calculator.NewSession(), "lcm(0, 0)", "lcm(0, 5)", "lcm(5, 0)", "gcd(0, 7)", "lcm(-4, 6)", "5!")
	wantResults(t, got, 0, 0, 0, 7, 12, 120)
}

func TestAMistakeIsExplainedAndLeavesTheWorksheetAsItWas(t *testing.T) {
	tests := []struct{ line, message string }{
		{"sqrt(-1)", "the root of a negative number is not real"},
		{"ln(0)", "the logarithm is not defined"},
		{"log(2, 1)", "the logarithm is not defined"},
		{"(-1)!", "the factorial needs a whole number from 0 to 170"},
		{"171!", "the factorial needs a whole number from 0 to 170"},
		{"2.5!", "the factorial needs a whole number from 0 to 170"},
		{"(-8) ^ 0.5", "the power is not a real number"},
		{"round(1, 16)", "round to 0 to 15 digits"},
		{"round(1, -1)", "round to 0 to 15 digits"},
		{"round(1, 2, 3)", "wrong number of arguments for 'round'"},
		{"round()", "wrong number of arguments for 'round'"},
		{"log()", "wrong number of arguments for 'log'"},
		{"lcm(1)", "wrong number of arguments for 'lcm'"},
		{"lcm(1, 2, 3)", "wrong number of arguments for 'lcm'"},
		{"gcd(1, 2, 3)", "wrong number of arguments for 'gcd'"},
		{"mean()", "at least one value is needed"},
		{"min()", "at least one value is needed"},
		{"max()", "at least one value is needed"},
		{"median()", "at least one value is needed"},
		{"stdev()", "at least one value is needed"},
		{"1.2.3", "'1.2.3' is not a number"},
		{"2 $ 3", "unexpected '$' at 2"},
	}
	for _, tt := range tests {
		t.Run(tt.line, func(t *testing.T) {
			session := calculator.NewSession()
			evaluate(t, session, "x = 5")
			_, err := session.Evaluate(tt.line)
			wantError(t, err, tt.message)
			_, err = session.Evaluate("x = " + tt.line)
			wantError(t, err, "")

			wantValue(t, session.Answer(), nil, 5)
			wantValue(t, evaluate(t, session, "x"), nil, 5)
			want := []calculator.HistoryEntry{{Expression: "x = 5", Result: 5}, {Expression: "x", Result: 5}}
			if got := session.History(); !slices.Equal(got, want) {
				t.Errorf("got history %v, want %v", got, want)
			}
		})
	}
}
