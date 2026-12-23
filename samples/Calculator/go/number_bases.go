package calculator

import "strings"

const digits = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ"

// FormatBase writes a whole number in base 2 to 36.
func FormatBase(value int64, base int) (string, error) {
	if err := requireBase(base); err != nil {
		return "", err
	}

	if value == 0 {
		return "0", nil
	}

	text := ""
	for rest := uint64(abs(value)); rest > 0; rest /= uint64(base) {
		text = string(digits[rest%uint64(base)]) + text
	}

	if value < 0 {
		return "-" + text, nil
	}

	return text, nil
}

// ParseBase reads a whole number in base 2 to 36.
func ParseBase(text string, base int) (int64, error) {
	if err := requireBase(base); err != nil {
		return 0, err
	}

	rest, negative := strings.CutPrefix(text, "-")
	if len(rest) == 0 {
		return 0, errorf("a number needs digits")
	}

	value := int64(0)
	for _, c := range strings.ToUpper(rest) {
		digit := strings.IndexRune(digits, c)
		if digit < 0 || digit >= base {
			return 0, errorf("'%c' is not a digit in base %d", c, base)
		}

		value = value*int64(base) + int64(digit)
	}

	if negative {
		return -value, nil
	}

	return value, nil
}

func requireBase(base int) error {
	if base < 2 || base > 36 {
		return errorf("the base must be 2 to 36")
	}

	return nil
}
