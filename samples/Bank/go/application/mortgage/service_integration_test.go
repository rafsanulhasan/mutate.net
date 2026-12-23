package mortgage_test

import (
	"slices"
	"testing"

	"github.com/google/uuid"

	"example.com/bank/application"
	"example.com/bank/application/customers"
	"example.com/bank/domain"
	"example.com/bank/infrastructure"
	"example.com/bank/internal/banktest"
)

func request(customerID uuid.UUID, amount domain.Amount) application.ProductRequest {
	return application.ProductRequest{CustomerID: customerID, Amount: amount, TermMonths: 60, Currency: "EUR"}
}

func TestQuoteForAnEligibleCustomerSucceeds(t *testing.T) {
	fixture := banktest.New(t)
	customer := fixture.NewCustomer(t)
	quote, err := fixture.Mortgage.Quote(request(customer.ID, 2_000_00))
	if err != nil {
		t.Fatal(err)
	}

	if quote.Amount != 2_000_00 || quote.Tier != domain.TierBronze || quote.ManualReview {
		t.Errorf("got %+v, want 2000.00, bronze and no review", quote)
	}

	if quote.Rate != 39_000 {
		t.Errorf("got a rate of %d, want 39_000", quote.Rate)
	}

	if quote.MonthlyAmount < 36_72 || quote.MonthlyAmount > 36_76 {
		t.Errorf("got a monthly amount of %s, want 36.72 to 36.76", quote.MonthlyAmount)
	}
}

func TestQuoteForAnUnknownCustomerFails(t *testing.T) {
	_, err := banktest.New(t).Mortgage.Quote(request(uuid.New(), 2_000_00))
	banktest.WantCode(t, err, "customer.notFound")
}

func TestQuoteForACustomerOutsideTheMarketsIsRefused(t *testing.T) {
	fixture := banktest.New(t)
	customer := fixture.NewCustomer(t, func(r *customers.RegisterCustomer) { r.Country = "PT" })
	_, err := fixture.Mortgage.Quote(request(customer.ID, 2_000_00))
	banktest.WantCode(t, err, "customer.notEligible")
}

func TestAnInvalidRequestIsRefused(t *testing.T) {
	_, err := banktest.New(t).Mortgage.Quote(request(uuid.New(), 0))
	banktest.WantCode(t, err, "amount.positive")
	if domain.HasCode(err, "customer.notFound") {
		t.Errorf("got %v, want the request refused before the customer is looked up", err)
	}
}

func TestOpenBooksTheContractAndNotifies(t *testing.T) {
	fixture := banktest.New(t)
	customer := fixture.NewCustomer(t)
	contract, err := fixture.Mortgage.Open(request(customer.ID, 2_000_00))
	if err != nil {
		t.Fatal(err)
	}

	if contract.Product != "MOR8" || contract.StartsOn != domain.NewDate(2026, 6, 15) {
		t.Errorf("got %+v, want MOR8 from 2026-06-15", contract)
	}

	account, ok := fixture.AccountRepository.Get(contract.AccountID)
	if !ok || account.Balance() != -2_000_00 {
		t.Errorf("got account %+v, want a balance of -2000.00", account)
	}

	notified := slices.ContainsFunc(fixture.Notifications.Sent(), func(n infrastructure.Notification) bool {
		return n.CustomerID == customer.ID && n.Template == "MOR8.opened"
	})
	if !notified {
		t.Error("the customer was not notified")
	}

	if held := fixture.Contracts["MOR8"].ByCustomer(customer.ID); len(held) != 1 {
		t.Errorf("got %d contracts, want 1", len(held))
	}
}

func TestMonthEndBooksInterestAndFeesForOpenContracts(t *testing.T) {
	fixture := banktest.NewSlow(t)
	customer := fixture.NewCustomer(t)
	if _, err := fixture.Mortgage.Open(request(customer.ID, 2_000_00)); err != nil {
		t.Fatal(err)
	}

	result, err := fixture.Mortgage.ApplyMonthEnd(domain.NewDate(2026, 6, 30))
	if err != nil {
		t.Fatal(err)
	}

	if result.Contracts != 1 {
		t.Errorf("got %d contracts, want 1", result.Contracts)
	}

	if result.Credited < 36_72 || result.Credited > 36_76 {
		t.Errorf("got a credit of %s, want 36.72 to 36.76", result.Credited)
	}

	if result.Charged <= 0 {
		t.Errorf("got %s charged, want more than nothing", result.Charged)
	}
}
