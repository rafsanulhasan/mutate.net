// Package reporting works out portfolio figures across products, for management reports.
package reporting

import (
	"bytes"
	"cmp"
	"errors"
	"slices"

	"github.com/google/uuid"

	"example.com/bank/application"
	"example.com/bank/domain"
)

// ErrCountNotPositive is returned for a list of no customers.
var ErrCountNotPositive = errors.New("the count must be positive")

// ExposureLine is the active contracts of one product.
type ExposureLine struct {
	Product     string
	Contracts   int
	Amount      domain.Amount
	AverageRate domain.Rate
}

// CustomerExposure is what one customer holds in contracts.
type CustomerExposure struct {
	CustomerID uuid.UUID
	Amount     domain.Amount
}

// Service works out portfolio figures.
type Service struct {
	stores    []application.ContractRepository
	customers application.CustomerRepository
	clock     application.Clock
}

// NewService makes the service over the contracts of every product.
func NewService(stores []application.ContractRepository, customers application.CustomerRepository, clock application.Clock) *Service {
	return &Service{stores, customers, clock}
}

// Exposure adds up the active contracts by product, with their average rate to 4 decimals.
func (s *Service) Exposure() []ExposureLine {
	stores := slices.Clone(s.stores)
	slices.SortStableFunc(stores, func(a, b application.ContractRepository) int {
		return cmp.Compare(a.Product(), b.Product())
	})

	today := application.Today(s.clock)
	var lines []ExposureLine
	for _, store := range stores {
		line := ExposureLine{Product: store.Product()}
		var weighted int64
		for _, contract := range store.All() {
			if contract.IsActiveOn(today) {
				line.Contracts++
				line.Amount += contract.Amount
				weighted += int64(contract.Rate) * int64(contract.Amount)
			}
		}

		if line.Contracts == 0 {
			continue
		}

		if line.Amount != 0 {
			line.AverageRate = domain.Rate(domain.DivRound(weighted, int64(line.Amount)*100) * 100)
		}

		lines = append(lines, line)
	}

	return lines
}

// ExposureByRisk adds up the contracts by the rating of their customer; an unknown customer counts as high risk.
func (s *Service) ExposureByRisk() map[domain.RiskRating]domain.Amount {
	risk := map[uuid.UUID]domain.RiskRating{}
	for _, customer := range s.customers.All() {
		risk[customer.ID] = customer.Risk
	}

	totals := map[domain.RiskRating]domain.Amount{}
	for _, store := range s.stores {
		for _, contract := range store.All() {
			rating, ok := risk[contract.CustomerID]
			if !ok {
				rating = domain.RiskHigh
			}

			totals[rating] += contract.Amount
		}
	}

	return totals
}

// TopCustomers lists the customers with the largest contracts, the largest first.
func (s *Service) TopCustomers(count int) ([]CustomerExposure, error) {
	if count <= 0 {
		return nil, ErrCountNotPositive
	}

	amounts := map[uuid.UUID]domain.Amount{}
	for _, store := range s.stores {
		for _, contract := range store.All() {
			amounts[contract.CustomerID] += contract.Amount
		}
	}

	top := make([]CustomerExposure, 0, len(amounts))
	for id, amount := range amounts {
		top = append(top, CustomerExposure{id, amount})
	}

	slices.SortFunc(top, func(a, b CustomerExposure) int {
		return cmp.Or(cmp.Compare(b.Amount, a.Amount), bytes.Compare(a.CustomerID[:], b.CustomerID[:]))
	})
	return top[:min(count, len(top))], nil
}
