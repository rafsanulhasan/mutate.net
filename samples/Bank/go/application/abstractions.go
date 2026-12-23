// Package application holds what the bank's services share: the ports to the infrastructure, contracts and validation.
package application

import (
	"time"

	"github.com/google/uuid"

	"example.com/bank/domain"
)

// Clock tells the time.
type Clock interface {
	Now() time.Time
}

// Today is the day on the clock, in UTC.
func Today(clock Clock) domain.Date {
	return domain.DateOf(clock.Now())
}

// CustomerRepository keeps the customers.
type CustomerRepository interface {
	Get(id uuid.UUID) (domain.Customer, bool)
	Add(customer domain.Customer)
	Update(customer domain.Customer)
	All() []domain.Customer
}

// AccountRepository keeps the accounts.
type AccountRepository interface {
	Get(id uuid.UUID) (*domain.Account, bool)
	Add(account *domain.Account)
	ByCustomer(customerID uuid.UUID) []*domain.Account
	All() []*domain.Account
}

// Ledger keeps the bookings.
type Ledger interface {
	Post(entry domain.LedgerEntry)
	// ForAccount lists the bookings of an account, the oldest first.
	ForAccount(accountID uuid.UUID) []domain.LedgerEntry
}

// NotificationSender sends messages to customers.
type NotificationSender interface {
	Send(customerID uuid.UUID, template string, values map[string]string)
}

// ExchangeRates quotes what one unit of a currency is worth in another.
type ExchangeRates interface {
	Rate(from, to string) (domain.Rate, bool)
}

// ProductContract is a product held by a customer, kept by the product's own repository.
type ProductContract struct {
	ID         uuid.UUID
	CustomerID uuid.UUID
	AccountID  uuid.UUID
	Product    string
	Amount     domain.Amount
	TermMonths int
	Rate       domain.Rate
	Tier       domain.ProductTier
	StartsOn   domain.Date
}

// EndsOn is the first day after the term; a contract without a term does not end.
func (c ProductContract) EndsOn() domain.Date {
	if c.TermMonths == 0 {
		return domain.MaxDate
	}

	return c.StartsOn.AddMonths(c.TermMonths)
}

// IsActiveOn reports whether a day is within the term.
func (c ProductContract) IsActiveOn(day domain.Date) bool {
	return day >= c.StartsOn && day < c.EndsOn()
}

// ContractRepository keeps the contracts of one product.
type ContractRepository interface {
	Product() string
	Add(contract ProductContract)
	All() []ProductContract
	ByCustomer(customerID uuid.UUID) []ProductContract
}

// MonthEndParticipant is a product that takes part in month-end processing.
type MonthEndParticipant interface {
	Product() string
	ApplyMonthEnd(monthEnd domain.Date) (MonthEndResult, error)
}

// MonthEndResult is what month-end processing booked for one product.
type MonthEndResult struct {
	Product   string
	Contracts int
	Credited  domain.Amount
	Charged   domain.Amount
}

// Net is what the customers gained.
func (r MonthEndResult) Net() domain.Amount {
	return r.Credited - r.Charged
}
