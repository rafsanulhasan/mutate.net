package calculator

import "math"

// Call calls the function an expression names.
func Call(name string, arguments []float64) (float64, error) {
	least, most := argumentCount(name)
	if len(arguments) < least || len(arguments) > most {
		return 0, errorf("wrong number of arguments for '%s'", name)
	}

	switch name {
	case "sqrt":
		return SquareRoot(arguments[0])
	case "abs":
		return math.Abs(arguments[0]), nil
	case "sin":
		return math.Sin(arguments[0]), nil
	case "cos":
		return math.Cos(arguments[0]), nil
	case "tan":
		return math.Tan(arguments[0]), nil
	case "ln":
		return Logarithm(arguments[0], math.E)
	case "log":
		base := 10.0
		if len(arguments) == 2 {
			base = arguments[1]
		}

		return Logarithm(arguments[0], base)
	case "round":
		digits := 0
		if len(arguments) == 2 {
			digits = int(arguments[1])
		}

		return Round(arguments[0], digits)
	case "gcd":
		return float64(GreatestCommonDivisor(int64(arguments[0]), int64(arguments[1]))), nil
	case "lcm":
		return float64(LeastCommonMultiple(int64(arguments[0]), int64(arguments[1]))), nil
	case "sum":
		return Sum(arguments), nil
	case "mean":
		return Mean(arguments)
	case "median":
		return Median(arguments)
	case "stdev":
		return StandardDeviation(arguments)
	case "min":
		return Smallest(arguments)
	case "max":
		return Largest(arguments)
	default:
		return 0, errorf("unknown function '%s'", name)
	}
}

// argumentCount is the least and most arguments a function takes.
func argumentCount(name string) (least, most int) {
	switch name {
	case "sqrt", "abs", "sin", "cos", "tan", "ln":
		return 1, 1
	case "log", "round":
		return 1, 2
	case "gcd", "lcm":
		return 2, 2
	default:
		return 0, math.MaxInt
	}
}
