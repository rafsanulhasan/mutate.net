package calculator_test

import (
	"fmt"
	"testing"

	"example.com/calculator"
)

func TestFormatsAndParses(t *testing.T) {
	tests := []struct {
		value int64
		base  int
		text  string
	}{
		{10, 2, "1010"},
		{255, 16, "FF"},
		{-255, 16, "-FF"},
		{35, 36, "Z"},
		{0, 2, "0"},
	}
	for _, tt := range tests {
		t.Run(fmt.Sprintf("%d base %d", tt.value, tt.base), func(t *testing.T) {
			if text, err := calculator.FormatBase(tt.value, tt.base); err != nil || text != tt.text {
				t.Errorf("FormatBase = %q, %v, want %q", text, err, tt.text)
			}

			if value, err := calculator.ParseBase(tt.text, tt.base); err != nil || value != tt.value {
				t.Errorf("ParseBase = %d, %v, want %d", value, err, tt.value)
			}
		})
	}
}

func TestParsesLowerCase(t *testing.T) {
	if got, err := calculator.ParseBase("ff", 16); err != nil || got != 255 {
		t.Errorf("got %d, %v, want 255", got, err)
	}
}

func TestRejectsOtherText(t *testing.T) {
	tests := []struct {
		text    string
		base    int
		message string
	}{
		{"", 10, "a number needs digits"},
		{"-", 10, "a number needs digits"},
		{"12", 2, "'2' is not a digit in base 2"},
		{"1?", 10, "'?' is not a digit in base 10"},
		{"1", 1, "the base must be 2 to 36"},
		{"1", 37, "the base must be 2 to 36"},
	}
	for _, tt := range tests {
		t.Run(fmt.Sprintf("%q base %d", tt.text, tt.base), func(t *testing.T) {
			_, err := calculator.ParseBase(tt.text, tt.base)
			wantError(t, err, tt.message)
		})
	}
}

func TestFormatsInBase2To36Only(t *testing.T) {
	_, err := calculator.FormatBase(1, 1)
	wantError(t, err, "")
	_, err = calculator.FormatBase(1, 37)
	wantError(t, err, "")
}
