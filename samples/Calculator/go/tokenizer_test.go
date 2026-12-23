package calculator_test

import (
	"slices"
	"testing"

	"example.com/calculator"
)

func tokenize(t *testing.T, text string) []calculator.Token {
	t.Helper()
	tokens, err := calculator.Tokenize(text)
	if err != nil {
		t.Fatalf("Tokenize(%q): %v", text, err)
	}

	return tokens
}

func texts(tokens []calculator.Token) []string {
	var result []string
	for _, token := range tokens {
		result = append(result, token.Text)
	}

	return result
}

func TestReadsANumber(t *testing.T) {
	tests := []struct {
		text  string
		value float64
	}{
		{"7", 7},
		{"12.5", 12.5},
		{".5", 0.5},
		{"2e3", 2000},
		{"25e-1", 2.5},
		{"1e+2", 100},
		{"90", 90},
	}
	for _, tt := range tests {
		t.Run(tt.text, func(t *testing.T) {
			want := []calculator.Token{
				{Kind: calculator.TokenNumber, Text: tt.text, Value: tt.value, Position: 0},
				{Kind: calculator.TokenEnd, Text: "", Value: 0, Position: len(tt.text)},
			}
			if got := tokenize(t, tt.text); !slices.Equal(got, want) {
				t.Errorf("got %v, want %v", got, want)
			}
		})
	}
}

func TestSplitsNamesNumbersAndSymbols(t *testing.T) {
	tokens := tokenize(t, "x_1 +\t2*Zz(a9)")

	if got, want := texts(tokens), []string{"x_1", "+", "2", "*", "Zz", "(", "a9", ")", ""}; !slices.Equal(got, want) {
		t.Errorf("got texts %q, want %q", got, want)
	}

	var positions []int
	for _, token := range tokens {
		positions = append(positions, token.Position)
	}

	if want := []int{0, 4, 6, 7, 8, 10, 11, 13, 14}; !slices.Equal(positions, want) {
		t.Errorf("got positions %v, want %v", positions, want)
	}

	if tokens[0].Kind != calculator.TokenName || tokens[1].Kind != calculator.TokenSymbol {
		t.Errorf("got kinds %v and %v, want a name and a symbol", tokens[0].Kind, tokens[1].Kind)
	}
}

func TestAnEWithoutDigitsIsAName(t *testing.T) {
	if got, want := texts(tokenize(t, "2e")), []string{"2", "e", ""}; !slices.Equal(got, want) {
		t.Errorf("got %q, want %q", got, want)
	}

	if got, want := texts(tokenize(t, "2e+")), []string{"2", "e", "+", ""}; !slices.Equal(got, want) {
		t.Errorf("got %q, want %q", got, want)
	}
}

func TestRejectsWhatItDoesNotKnow(t *testing.T) {
	tests := []struct{ text, message string }{
		{"1.2.3", "'1.2.3' is not a number"},
		{".", "'.' is not a number"},
		{"1 # 2", "unexpected '#' at 2"},
	}
	for _, tt := range tests {
		t.Run(tt.text, func(t *testing.T) {
			_, err := calculator.Tokenize(tt.text)
			wantError(t, err, tt.message)
		})
	}
}
