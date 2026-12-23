package calculator

import (
	"strconv"
	"strings"
	"unicode/utf8"
)

const symbols = "+-*/%^!(),="

// Tokenize splits an expression into numbers, names and symbols, with an end token after them.
func Tokenize(text string) ([]Token, error) {
	var tokens []Token
	position := 0
	for position < len(text) {
		c := text[position]
		switch {
		case c == ' ' || c == '\t':
			position++
		case isDigit(c) || c == '.':
			end := numberEnd(text, position)
			number := text[position:end]
			value, err := strconv.ParseFloat(number, 64)
			if err != nil {
				return nil, errorf("'%s' is not a number", number)
			}

			tokens = append(tokens, Token{TokenNumber, number, value, position})
			position = end
		case isLetter(c):
			end := position + 1
			for end < len(text) && (isLetter(text[end]) || isDigit(text[end])) {
				end++
			}

			tokens = append(tokens, Token{TokenName, text[position:end], 0, position})
			position = end
		case strings.IndexByte(symbols, c) >= 0:
			tokens = append(tokens, Token{TokenSymbol, string(c), 0, position})
			position++
		default:
			unknown, _ := utf8.DecodeRuneInString(text[position:])
			return nil, errorf("unexpected '%c' at %d", unknown, position)
		}
	}

	return append(tokens, Token{TokenEnd, "", 0, len(text)}), nil
}

// numberEnd is the end of digits, an optional fraction and an optional exponent ("12.5e-3").
func numberEnd(text string, start int) int {
	end := start
	for end < len(text) && (isDigit(text[end]) || text[end] == '.') {
		end++
	}

	if end < len(text) && text[end] == 'e' {
		exponent := end + 1
		if exponent < len(text) && (text[exponent] == '+' || text[exponent] == '-') {
			exponent++
		}

		if exponent < len(text) && isDigit(text[exponent]) {
			end = exponent
			for end < len(text) && isDigit(text[end]) {
				end++
			}
		}
	}

	return end
}

func isDigit(c byte) bool {
	return c >= '0' && c <= '9'
}

func isLetter(c byte) bool {
	return (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || c == '_'
}
