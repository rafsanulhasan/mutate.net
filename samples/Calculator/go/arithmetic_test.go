package calculator_test

import (
	"fmt"
	"math"
	"testing"

	"example.com/calculator"
)

func TestDivides(t *testing.T) {
	got, err := calculator.Divide(5, 2)
	wantValue(t, got, err, 2.5)

	_, err = calculator.Divide(5, 0)
	wantError(t, err, "cannot divide by zero")
}

func TestTheRemainderHasTheSignOfTheDivisor(t *testing.T) {
	got, err := calculator.Modulo(7, 3)
	wantValue(t, got, err, 1)
	got, err = calculator.Modulo(7, -3)
	wantValue(t, got, err, -2)

	_, err = calculator.Modulo(7, 0)
	wantError(t, err, "")
}

func TestRaisesToAPower(t *testing.T) {
	got, err := calculator.Power(2, 10)
	wantValue(t, got, err, 1024)
	got, err = calculator.Power(0, 2)
	wantValue(t, got, err, 0)
	got, err = calculator.Power(0, 0)
	wantValue(t, got, err, 1)

	_, err = calculator.Power(0, -1)
	wantError(t, err, "cannot divide by zero")
	_, err = calculator.Power(-8, 0.5)
	wantError(t, err, "the power is not a real number")
}

func TestTakesRoots(t *testing.T) {
	got, err := calculator.SquareRoot(9)
	wantValue(t, got, err, 3)
	got, err = calculator.SquareRoot(0)
	wantValue(t, got, err, 0)

	_, err = calculator.SquareRoot(-1)
	wantError(t, err, "")
}

func TestTakesLogarithms(t *testing.T) {
	if got, err := calculator.Logarithm(32, 2); err != nil || !closeTo(got, 5) {
		t.Errorf("Logarithm(32, 2) = %v, %v, want 5", got, err)
	}

	if got, err := calculator.Logarithm(2, 0.5); err != nil || !closeTo(got, -1) {
		t.Errorf("Logarithm(2, 0.5) = %v, %v, want -1", got, err)
	}
}

func TestSomeLogarithmsAreNotDefined(t *testing.T) {
	tests := []struct{ value, base float64 }{
		{0, 10},
		{-1, 10},
		{5, 0},
		{5, -2},
		{5, 1},
	}
	for _, tt := range tests {
		t.Run(fmt.Sprintf("%v base %v", tt.value, tt.base), func(t *testing.T) {
			_, err := calculator.Logarithm(tt.value, tt.base)
			wantError(t, err, "")
		})
	}
}

func TestTakesFactorials(t *testing.T) {
	tests := []struct{ value, want float64 }{
		{0, 1},
		{1, 1},
		{5, 120},
		{10, 3628800},
	}
	for _, tt := range tests {
		t.Run(fmt.Sprint(tt.value), func(t *testing.T) {
			got, err := calculator.Factorial(tt.value)
			wantValue(t, got, err, tt.want)
		})
	}
}

func TestTheFactorialNeedsAWholeNumberInRange(t *testing.T) {
	if got, err := calculator.Factorial(170); err != nil || math.IsInf(got, 0) || math.IsNaN(got) {
		t.Errorf("Factorial(170) = %v, %v, want a finite number", got, err)
	}

	for _, value := range []float64{171, -1, 2.5} {
		_, err := calculator.Factorial(value)
		wantError(t, err, "")
	}
}

func TestFindsTheGreatestCommonDivisor(t *testing.T) {
	tests := []struct{ left, right, want int64 }{
		{12, 18, 6},
		{-12, 18, 6},
		{17, 5, 1},
		{0, 4, 4},
		{4, 0, 4},
	}
	for _, tt := range tests {
		t.Run(fmt.Sprintf("%d and %d", tt.left, tt.right), func(t *testing.T) {
			if got := calculator.GreatestCommonDivisor(tt.left, tt.right); got != tt.want {
				t.Errorf("got %d, want %d", got, tt.want)
			}
		})
	}
}

func TestFindsTheLeastCommonMultiple(t *testing.T) {
	tests := []struct{ left, right, want int64 }{
		{4, 6, 12},
		{-4, 6, 12},
		{0, 6, 0},
		{6, 0, 0},
	}
	for _, tt := range tests {
		t.Run(fmt.Sprintf("%d and %d", tt.left, tt.right), func(t *testing.T) {
			if got := calculator.LeastCommonMultiple(tt.left, tt.right); got != tt.want {
				t.Errorf("got %d, want %d", got, tt.want)
			}
		})
	}
}

func TestRoundsHalfAwayFromZero(t *testing.T) {
	tests := []struct {
		value  float64
		digits int
		want   float64
	}{
		{2.5, 0, 3},
		{-2.5, 0, -3},
		{2.4, 0, 2},
		{1.25, 1, 1.3},
		{1234.5678, 2, 1234.57},
		{0, 3, 0},
	}
	for _, tt := range tests {
		t.Run(fmt.Sprintf("%v to %d", tt.value, tt.digits), func(t *testing.T) {
			if got, err := calculator.Round(tt.value, tt.digits); err != nil || !closeTo(got, tt.want) {
				t.Errorf("got %v, %v, want %v", got, err, tt.want)
			}
		})
	}
}

func TestRoundsTo0To15Digits(t *testing.T) {
	got, err := calculator.Round(1, 15)
	wantValue(t, got, err, 1)

	_, err = calculator.Round(1, -1)
	wantError(t, err, "")
	_, err = calculator.Round(1, 16)
	wantError(t, err, "")
}

func TestKnowsPrimes(t *testing.T) {
	tests := []struct {
		value int64
		want  bool
	}{
		{-3, false},
		{1, false},
		{2, true},
		{3, true},
		{4, false},
		{9, false},
		{97, true},
	}
	for _, tt := range tests {
		t.Run(fmt.Sprint(tt.value), func(t *testing.T) {
			if got := calculator.IsPrime(tt.value); got != tt.want {
				t.Errorf("got %t, want %t", got, tt.want)
			}
		})
	}
}
