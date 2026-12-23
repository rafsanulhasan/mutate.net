package calculator_test

import (
	"testing"

	"example.com/calculator"
)

func TestSumsAndAverages(t *testing.T) {
	if got := calculator.Sum([]float64{1, 2, 3, 4}); got != 10 {
		t.Errorf("Sum = %v, want 10", got)
	}

	if got := calculator.Sum(nil); got != 0 {
		t.Errorf("Sum of nothing = %v, want 0", got)
	}

	got, err := calculator.Mean([]float64{1, 2, 3, 4})
	wantValue(t, got, err, 2.5)
}

func TestTheMedianIsTheMiddleOrTheMeanOfTheTwoMiddleValues(t *testing.T) {
	got, err := calculator.Median([]float64{5, 3, 1})
	wantValue(t, got, err, 3)
	got, err = calculator.Median([]float64{9, 1, 3, 5})
	wantValue(t, got, err, 4)
}

func TestMeasuresSpread(t *testing.T) {
	values := []float64{2, 4, 4, 4, 5, 5, 7, 9}
	got, err := calculator.Variance(values)
	wantValue(t, got, err, 4)
	got, err = calculator.StandardDeviation(values)
	wantValue(t, got, err, 2)
}

func TestFindsTheEnds(t *testing.T) {
	got, err := calculator.Smallest([]float64{2, -1, 4})
	wantValue(t, got, err, -1)
	got, err = calculator.Largest([]float64{2, 4, -1})
	wantValue(t, got, err, 4)
}

func TestNeedsValues(t *testing.T) {
	_, err := calculator.Mean(nil)
	wantError(t, err, "")
	_, err = calculator.Median(nil)
	wantError(t, err, "")
	_, err = calculator.Variance(nil)
	wantError(t, err, "")
	_, err = calculator.Smallest(nil)
	wantError(t, err, "")
	_, err = calculator.Largest(nil)
	wantError(t, err, "")
}
