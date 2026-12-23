package foreignexchange

import (
	"fmt"
	"unicode/utf8"

	"github.com/google/uuid"

	"example.com/bank/application"
	"example.com/bank/domain"
)

// MaxAmount is the largest amount of a contract.
const MaxAmount domain.Amount = 1_000_000_00

// The terms of a contract, in months.
const (
	MinTerm = 0
	MaxTerm = 0
)

// Validator checks a request for the product.
type Validator struct {
	application.Validator[application.ProductRequest]
}

// NewValidator makes the validator with its rules.
func NewValidator() *Validator {
	v := &Validator{}
	v.RuleFor(func(r application.ProductRequest) bool { return r.CustomerID != uuid.Nil }, "customer.required", "A customer is required.")
	v.RuleFor(func(r application.ProductRequest) bool { return r.Amount > 0 }, "amount.positive", "The amount must be positive.")
	v.RuleFor(func(r application.ProductRequest) bool { return r.Amount <= MaxAmount }, "amount.max", fmt.Sprintf("The amount may not exceed %d.", MaxAmount/100))
	v.RuleFor(func(r application.ProductRequest) bool { return r.TermMonths >= MinTerm && r.TermMonths <= MaxTerm }, "term.range", fmt.Sprintf("The term must be %d to %d months.", MinTerm, MaxTerm))
	v.RuleFor(func(r application.ProductRequest) bool { return domain.IsSupportedCurrency(r.Currency) }, "currency.unsupported", "The currency is not supported.")
	v.RuleFor(func(r application.ProductRequest) bool { return utf8.RuneCountInString(r.Purpose) <= 200 }, "purpose.length", "The purpose is too long.")
	return v
}
