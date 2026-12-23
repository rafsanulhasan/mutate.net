package customers

import (
	"strings"
	"unicode"
	"unicode/utf8"

	"example.com/bank/application"
	"example.com/bank/domain"
)

// RegisterCustomer is a request to become a customer.
type RegisterCustomer struct {
	Name          string
	DateOfBirth   domain.Date
	Country       string
	Segment       domain.Segment
	MonthlyIncome domain.Amount
}

// Validator checks a registration.
type Validator struct {
	application.Validator[RegisterCustomer]
}

// NewValidator makes the validator with its rules.
func NewValidator() *Validator {
	v := &Validator{}
	v.RuleFor(func(r RegisterCustomer) bool { return strings.TrimSpace(r.Name) != "" }, "name.required", "A name is required.")
	v.RuleFor(func(r RegisterCustomer) bool { return utf8.RuneCountInString(r.Name) <= 100 }, "name.length", "The name is too long.")
	v.RuleFor(func(r RegisterCustomer) bool { return utf8.RuneCountInString(r.Country) == 2 && isUpper(r.Country) }, "country.format", "Use a two-letter country code.")
	v.RuleFor(func(r RegisterCustomer) bool { return !isSanctioned(r.Country) }, "country.sanctioned", "The bank does not serve this country.")
	v.RuleFor(func(r RegisterCustomer) bool { return r.MonthlyIncome >= 0 }, "income.negative", "The income cannot be negative.")
	v.RuleFor(func(r RegisterCustomer) bool { return r.DateOfBirth.Year() >= 1900 }, "dob.range", "The date of birth is not plausible.")
	return v
}

func isUpper(text string) bool {
	return !strings.ContainsFunc(text, func(c rune) bool { return !unicode.IsUpper(c) })
}

func isSanctioned(country string) bool {
	return country == "XX" || country == "ZZ"
}
