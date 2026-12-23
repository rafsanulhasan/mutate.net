package domain

import (
	"fmt"
	"math/big"
	"strconv"
	"strings"
)

// NewIBAN builds an account number in IBAN form.
func NewIBAN(country, bank string, number int64) string {
	country = strings.ToUpper(country)
	bban := strings.ToUpper(bank) + fmt.Sprintf("%010d", number)
	check := 98 - mod97(bban+country+"00")
	return fmt.Sprintf("%s%02d%s", country, check, bban)
}

// IsValidIBAN checks the length, the characters and the check digits; spaces are ignored.
func IsValidIBAN(iban string) bool {
	compact := strings.ToUpper(strings.ReplaceAll(iban, " ", ""))
	if len(compact) < 15 || len(compact) > 34 {
		return false
	}

	for _, c := range compact {
		if !isLetter(c) && !isDigit(c) {
			return false
		}
	}

	return mod97(compact[4:]+compact[:4]) == 1
}

// mod97 reads letters as 10 to 35; the text holds nothing but capital letters and digits.
func mod97(text string) int64 {
	var digits strings.Builder
	for _, c := range text {
		if isLetter(c) {
			digits.WriteString(strconv.Itoa(int(c - 'A' + 10)))
		} else {
			digits.WriteRune(c)
		}
	}

	number, _ := new(big.Int).SetString(digits.String(), 10)
	return number.Mod(number, big.NewInt(97)).Int64()
}

func isLetter(c rune) bool { return c >= 'A' && c <= 'Z' }

func isDigit(c rune) bool { return c >= '0' && c <= '9' }
