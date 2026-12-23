// Package customers registers customers and keeps their risk rating.
package customers

import (
	"strings"

	"github.com/google/uuid"

	"example.com/bank/application"
	"example.com/bank/domain"
)

// Service registers customers and keeps their risk rating.
type Service struct {
	customers application.CustomerRepository
	accounts  application.AccountRepository
	validator *Validator
	clock     application.Clock
}

// NewService makes the service.
func NewService(customers application.CustomerRepository, accounts application.AccountRepository, clock application.Clock) *Service {
	return &Service{customers, accounts, NewValidator(), clock}
}

// Register stores a new customer with an initial risk rating.
func (s *Service) Register(request RegisterCustomer) (domain.Customer, error) {
	if errs := s.validator.Validate(request); len(errs) > 0 {
		return domain.Customer{}, errs
	}

	if request.DateOfBirth > application.Today(s.clock) {
		return domain.Customer{}, domain.NewError("dob.future", "The date of birth is in the future.")
	}

	customer := domain.Customer{
		ID:            uuid.New(),
		Name:          strings.TrimSpace(request.Name),
		DateOfBirth:   request.DateOfBirth,
		Country:       request.Country,
		Risk:          InitialRisk(request),
		Segment:       request.Segment,
		MonthlyIncome: request.MonthlyIncome,
	}
	s.customers.Add(customer)
	return customer, nil
}

// InitialRisk adds up points for the country, the segment and the income.
func InitialRisk(request RegisterCustomer) domain.RiskRating {
	points := 0
	switch request.Country {
	case "NL", "BE", "DE", "LU":
	default:
		points += 2
	}

	if request.Segment == domain.SegmentBusiness {
		points++
	}

	if request.MonthlyIncome == 0 {
		points++
	} else if request.MonthlyIncome > 50_000_00 {
		points += 2
	}

	switch points {
	case 0:
		return domain.RiskLow
	case 1, 2:
		return domain.RiskMedium
	default:
		return domain.RiskHigh
	}
}

// ReviewRisk raises the rating of deeply overdrawn customers and lowers that of customers in good standing.
func (s *Service) ReviewRisk(customerID uuid.UUID) (domain.Customer, error) {
	customer, ok := s.customers.Get(customerID)
	if !ok {
		return domain.Customer{}, domain.NotFound("customer")
	}

	held := s.accounts.ByCustomer(customerID)
	var overdrawn domain.Amount
	for _, account := range held {
		if account.Balance() < 0 {
			overdrawn += -account.Balance()
		}
	}

	if overdrawn > customer.MonthlyIncome*3 && customer.Risk < domain.RiskHigh {
		customer.Risk++
	} else if overdrawn == 0 && len(held) >= 2 && customer.Risk == domain.RiskMedium {
		customer.Risk = domain.RiskLow
	}

	s.customers.Update(customer)
	return customer, nil
}
