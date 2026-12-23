package application

import (
	"github.com/google/uuid"

	"example.com/bank/domain"
)

type rule[T any] struct {
	holds func(request T) bool
	err   domain.Error
}

// Validator is a list of rules over a request; each broken rule is an error with a code.
type Validator[T any] struct {
	rules []rule[T]
}

// RuleFor adds a rule.
func (v *Validator[T]) RuleFor(holds func(request T) bool, code, message string) {
	v.rules = append(v.rules, rule[T]{holds, domain.NewError(code, message)})
}

// Validate returns an error for each rule the request breaks.
func (v *Validator[T]) Validate(request T) domain.Errors {
	var errs domain.Errors
	for _, rule := range v.rules {
		if !rule.holds(request) {
			errs = append(errs, rule.err)
		}
	}

	return errs
}

// IsValid reports whether the request breaks no rule.
func (v *Validator[T]) IsValid(request T) bool {
	return len(v.Validate(request)) == 0
}

// ProductRequest is a request for a product.
type ProductRequest struct {
	CustomerID uuid.UUID
	Amount     domain.Amount
	TermMonths int
	Currency   string
	Purpose    string
}

// RiskSignals are the signals a scoring product weighs.
type RiskSignals struct {
	Amount          domain.Amount
	CountryMismatch bool
	NewDevice       bool
	RecentAttempts  int
	AccountAgeDays  int
}

// Decision is the outcome of scoring.
type Decision int

// The decisions.
const (
	DecisionApprove Decision = iota
	DecisionReview
	DecisionBlock
)

func (d Decision) String() string {
	return [...]string{"Approve", "Review", "Block"}[d]
}
