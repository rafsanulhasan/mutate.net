package calculator

import (
	"math"
	"slices"
)

// Sum adds the values up; no values make 0.
func Sum(values []float64) float64 {
	total := 0.0
	for _, value := range values {
		total += value
	}

	return total
}

// Mean is the average of the values.
func Mean(values []float64) (float64, error) {
	if err := requireValues(values); err != nil {
		return 0, err
	}

	return Sum(values) / float64(len(values)), nil
}

// Median is the middle value, or the mean of the two middle values.
func Median(values []float64) (float64, error) {
	if err := requireValues(values); err != nil {
		return 0, err
	}

	sorted := slices.Sorted(slices.Values(values))
	middle := len(sorted) / 2
	if len(sorted)%2 == 1 {
		return sorted[middle], nil
	}

	return (sorted[middle-1] + sorted[middle]) / 2, nil
}

// Variance is the variance of a whole population.
func Variance(values []float64) (float64, error) {
	mean, err := Mean(values)
	if err != nil {
		return 0, err
	}

	total := 0.0
	for _, value := range values {
		total += (value - mean) * (value - mean)
	}

	return total / float64(len(values)), nil
}

// StandardDeviation is the standard deviation of a whole population.
func StandardDeviation(values []float64) (float64, error) {
	variance, err := Variance(values)
	return math.Sqrt(variance), err
}

// Smallest is the lowest value.
func Smallest(values []float64) (float64, error) {
	if err := requireValues(values); err != nil {
		return 0, err
	}

	smallest := values[0]
	for _, value := range values {
		if value < smallest {
			smallest = value
		}
	}

	return smallest, nil
}

// Largest is the highest value.
func Largest(values []float64) (float64, error) {
	if err := requireValues(values); err != nil {
		return 0, err
	}

	largest := values[0]
	for _, value := range values {
		if value > largest {
			largest = value
		}
	}

	return largest, nil
}

func requireValues(values []float64) error {
	if len(values) == 0 {
		return errorf("at least one value is needed")
	}

	return nil
}
