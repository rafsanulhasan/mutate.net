// Package banktest sets up a bank for tests, over the in-memory infrastructure.
package banktest

import (
	"testing"
	"time"

	"github.com/google/uuid"

	"example.com/bank"
	"example.com/bank/application"
	"example.com/bank/application/customers"
	"example.com/bank/domain"
	"example.com/bank/infrastructure"
)

// Now is the time on the clock of the bank.
var Now = time.Date(2026, 6, 15, 10, 0, 0, 0, time.UTC)

// Fixture is a bank with helpers for tests.
type Fixture struct {
	*bank.Bank
}

// New makes a bank with a small book of customers and products.
func New(t *testing.T) *Fixture {
	t.Helper()
	return seeded(t, 0)
}

// NewEmpty makes a bank with nothing in it.
func NewEmpty(t *testing.T) *Fixture {
	t.Helper()
	return withLatency(0)
}

// NewSlow makes an empty bank with a database-like delay on every repository call, for integration tests of 50 to 200 ms.
func NewSlow(t *testing.T) *Fixture {
	t.Helper()
	return withLatency(12 * time.Millisecond)
}

// NewEndToEnd makes a bank for tests that open every product: a book, and a short delay, as against a local database.
func NewEndToEnd(t *testing.T) *Fixture {
	t.Helper()
	return seeded(t, 2*time.Millisecond)
}

func withLatency(latency time.Duration) *Fixture {
	return &Fixture{bank.New(infrastructure.Options{Latency: latency, FixedNow: Now})}
}

func seeded(t *testing.T, latency time.Duration) *Fixture {
	t.Helper()
	fixture := withLatency(latency)
	segments := []domain.Segment{domain.SegmentPremier, domain.SegmentRetail, domain.SegmentRetail}
	for i := range 6 {
		customer := fixture.NewCustomer(t, func(r *customers.RegisterCustomer) {
			r.Segment = segments[i%len(segments)]
			r.MonthlyIncome = 3_000_00 + domain.Amount(i)*500_00
		})
		savings := application.ProductRequest{CustomerID: customer.ID, Amount: 1_500_00 + domain.Amount(i)*1_000_00, Currency: "EUR"}
		if _, err := fixture.Savings.Open(savings); err != nil {
			t.Fatalf("seeding savings: %v", err)
		}

		payments := application.ProductRequest{CustomerID: customer.ID, Amount: 250_00, Currency: "EUR"}
		if _, err := fixture.Payments.Open(payments); err != nil {
			t.Fatalf("seeding payments: %v", err)
		}
	}

	return fixture
}

// NewCustomer registers a retail customer from NL, born in 1985 with an income of 4,000.00, after any changes.
func (f *Fixture) NewCustomer(t *testing.T, changes ...func(*customers.RegisterCustomer)) domain.Customer {
	t.Helper()
	request := customers.RegisterCustomer{
		Name:          "Customer " + uuid.NewString()[:8],
		DateOfBirth:   domain.NewDate(1985, 3, 1),
		Country:       "NL",
		Segment:       domain.SegmentRetail,
		MonthlyIncome: 4_000_00,
	}
	for _, change := range changes {
		change(&request)
	}

	customer, err := f.Customers.Register(request)
	if err != nil {
		t.Fatalf("registering a customer: %v", err)
	}

	return customer
}

// NewAccount opens a current account for the customer and deposits an amount, if any.
func (f *Fixture) NewAccount(t *testing.T, customerID uuid.UUID, currency string, deposit, overdraft domain.Amount) *domain.Account {
	t.Helper()
	account, err := f.Accounts.Open(customerID, "CUR", currency, overdraft)
	if err != nil {
		t.Fatalf("opening an account: %v", err)
	}

	if deposit > 0 {
		if _, err := f.Accounts.Deposit(account.ID, deposit, "salary"); err != nil {
			t.Fatalf("depositing: %v", err)
		}
	}

	return account
}

// CustomerWithEveryProduct registers a customer and opens every product.
func (f *Fixture) CustomerWithEveryProduct(t *testing.T) domain.Customer {
	t.Helper()
	customer := f.NewCustomer(t, func(r *customers.RegisterCustomer) { r.MonthlyIncome = 6_000_00 })
	products := []struct {
		open   func(application.ProductRequest) (application.ProductContract, error)
		amount domain.Amount
		term   int
	}{
		{f.Savings.Open, 2_000_00, 0},
		{f.Checking.Open, 2_000_00, 0},
		{f.TermDeposit.Open, 2_000_00, 12},
		{f.Rewards.Open, 2_000_00, 0},
		{f.Mortgage.Open, 2_000_00, 60},
		{f.PersonalLoan.Open, 2_000_00, 36},
		{f.CarLoan.Open, 2_000_00, 36},
		{f.CreditCard.Open, 2_000_00, 36},
		{f.Payments.Open, 500_00, 0},
		{f.Fraud.Open, 500_00, 0},
		{f.ForeignExchange.Open, 500_00, 0},
		{f.Compliance.Open, 500_00, 0},
	}
	for i, product := range products {
		request := application.ProductRequest{CustomerID: customer.ID, Amount: product.amount, TermMonths: product.term, Currency: "EUR"}
		if _, err := product.open(request); err != nil {
			t.Fatalf("opening %s: %v", bank.ProductCodes[i], err)
		}
	}

	return customer
}

// WantCode checks that err is, or holds, an error with a code.
func WantCode(t *testing.T, err error, code string) {
	t.Helper()
	if !domain.HasCode(err, code) {
		t.Errorf("got error %v, want %s", err, code)
	}
}
