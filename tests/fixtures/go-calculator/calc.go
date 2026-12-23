// Package calculator is the sample that mutate.net's Go support is tested against.
package calculator

import (
	"errors"
	"fmt"
)

// ErrDivisionByZero is returned by Divide.
var ErrDivisionByZero = errors.New("division by zero")

func Add(a, b int) int {
	return a + b
}

func Divide(a, b float64) (float64, error) {
	if b == 0 {
		return 0, ErrDivisionByZero
	}

	return a / b, nil
}

func IsEven(value int) bool {
	return value%2 == 0
}

func Clamp(value, min, max int) int {
	if value < min {
		return min
	}

	if value > max {
		return max
	}

	return value
}

func Describe(value int) string {
	if value < 0 {
		return "negative"
	}

	if value == 0 {
		return "zero"
	}

	return fmt.Sprintf("positive %d", value)
}

func Negate(value int) int {
	return -value
}

func Power(value, exponent int) int {
	result := 1
	for i := 0; i < exponent; i++ {
		result *= value
	}

	return result
}
