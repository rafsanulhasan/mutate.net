// Package monthend runs month-end processing over every product.
package monthend

import (
	"cmp"
	"errors"
	"fmt"
	"slices"
	"time"

	"example.com/bank/application"
	"example.com/bank/domain"
)

// ErrNotLastDay is returned for a day that is not the last of its month.
var ErrNotLastDay = errors.New("month-end processing runs on the last day of a month")

// Report is the outcome of month-end processing, by product.
type Report struct {
	MonthEnd domain.Date
	Products []application.MonthEndResult
	Duration time.Duration
}

// TotalCredited adds up what was credited.
func (r Report) TotalCredited() domain.Amount {
	var total domain.Amount
	for _, product := range r.Products {
		total += product.Credited
	}

	return total
}

// TotalCharged adds up what was charged.
func (r Report) TotalCharged() domain.Amount {
	var total domain.Amount
	for _, product := range r.Products {
		total += product.Charged
	}

	return total
}

// Contracts counts the contracts processed.
func (r Report) Contracts() int {
	total := 0
	for _, product := range r.Products {
		total += product.Contracts
	}

	return total
}

// Largest is the product with the largest net amount, whatever its sign; false without products.
func (r Report) Largest() (application.MonthEndResult, bool) {
	if len(r.Products) == 0 {
		return application.MonthEndResult{}, false
	}

	return slices.MaxFunc(r.Products, func(a, b application.MonthEndResult) int {
		return cmp.Compare(a.Net().Abs(), b.Net().Abs())
	}), true
}

// Processor runs month-end processing over every product, one after the other.
type Processor struct {
	participants []application.MonthEndParticipant
	clock        application.Clock
}

// NewProcessor makes a processor over the products.
func NewProcessor(participants []application.MonthEndParticipant, clock application.Clock) *Processor {
	return &Processor{participants, clock}
}

// Run processes every product, in the order of the product codes.
func (p *Processor) Run(monthEnd domain.Date) (Report, error) {
	if (monthEnd + 1).Day() != 1 {
		return Report{}, fmt.Errorf("%s: %w", monthEnd, ErrNotLastDay)
	}

	started := p.clock.Now()
	ordered := slices.Clone(p.participants)
	slices.SortStableFunc(ordered, func(a, b application.MonthEndParticipant) int {
		return cmp.Compare(a.Product(), b.Product())
	})

	var results []application.MonthEndResult
	for _, participant := range ordered {
		result, err := participant.ApplyMonthEnd(monthEnd)
		if err != nil {
			return Report{}, fmt.Errorf("month end of %s: %w", participant.Product(), err)
		}

		results = append(results, result)
	}

	return Report{monthEnd, results, p.clock.Now().Sub(started)}, nil
}

// LastDayOf is the last day of a month.
func LastDayOf(year int, month time.Month) domain.Date {
	return domain.NewDate(year, month, 1).AddMonths(1) - 1
}
