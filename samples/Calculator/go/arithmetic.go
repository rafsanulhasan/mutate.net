// Package calculator works out expressions as a pocket calculator with functions, variables and a memory does.
package calculator

import "math"

// LargestFactorial is the largest number whose factorial a float64 holds.
const LargestFactorial = 170

// Divide divides left by right.
func Divide(left, right float64) (float64, error) {
	if right == 0 {
		return 0, errorf("cannot divide by zero")
	}

	return left / right, nil
}

// Modulo is the remainder, with the sign of the divisor.
func Modulo(left, right float64) (float64, error) {
	if right == 0 {
		return 0, errorf("cannot divide by zero")
	}

	return left - right*math.Floor(left/right), nil
}

// Power raises value to exponent.
func Power(value, exponent float64) (float64, error) {
	if value == 0 && exponent < 0 {
		return 0, errorf("cannot divide by zero")
	}

	result := math.Pow(value, exponent)
	if math.IsNaN(result) {
		return 0, errorf("the power is not a real number")
	}

	return result, nil
}

// SquareRoot is the root of a number that is not negative.
func SquareRoot(value float64) (float64, error) {
	if value < 0 {
		return 0, errorf("the root of a negative number is not real")
	}

	return math.Sqrt(value), nil
}

// Logarithm is the logarithm of value in the given base.
func Logarithm(value, base float64) (float64, error) {
	if value <= 0 || base <= 0 || base == 1 {
		return 0, errorf("the logarithm is not defined")
	}

	return math.Log(value) / math.Log(base), nil
}

// Factorial is value! for whole numbers from 0 to LargestFactorial.
func Factorial(value float64) (float64, error) {
	if value < 0 || value != math.Floor(value) || value > LargestFactorial {
		return 0, errorf("the factorial needs a whole number from 0 to %d", LargestFactorial)
	}

	result := 1.0
	for i := 2.0; i <= value; i++ {
		result *= i
	}

	return result, nil
}

// GreatestCommonDivisor is the largest number that divides both.
func GreatestCommonDivisor(left, right int64) int64 {
	a, b := abs(left), abs(right)
	for b != 0 {
		a, b = b, a%b
	}

	return a
}

// LeastCommonMultiple is the smallest number both divide, or 0 if either is 0.
func LeastCommonMultiple(left, right int64) int64 {
	if left == 0 || right == 0 {
		return 0
	}

	return abs(left / GreatestCommonDivisor(left, right) * right)
}

// Round rounds half away from zero.
func Round(value float64, digits int) (float64, error) {
	if digits < 0 || digits > 15 {
		return 0, errorf("round to 0 to 15 digits")
	}

	scale := math.Pow(10, float64(digits))
	shifted := math.Floor(math.Abs(value)*scale+0.5) / scale
	if value < 0 {
		return -shifted, nil
	}

	return shifted, nil
}

// IsPrime reports whether value is a prime number.
func IsPrime(value int64) bool {
	if value < 2 {
		return false
	}

	for divisor := int64(2); divisor*divisor <= value; divisor++ {
		if value%divisor == 0 {
			return false
		}
	}

	return true
}

func abs(value int64) int64 {
	if value < 0 {
		return -value
	}

	return value
}
