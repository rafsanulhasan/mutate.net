package foreignexchange_test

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
	return application.ProductRequest{CustomerID: customerID, Amount: amount, TermMonths: 0, Currency: "EUR"}
}

func TestQuoteForAnEligibleCustomerSucceeds(t *testing.T) {
	fixture := banktest.New(t)
	customer := fixture.NewCustomer(t)
	quote, err := fixture.ForeignExchange.Quote(request(customer.ID, 500_00))
	if err != nil {
		t.Fatal(err)
	}

	if quote.Amount != 500_00 || quote.Tier != domain.TierBronze || quote.ManualReview {
		t.Errorf("got %+v, want 500.00, bronze and no review", quote)
	}

	if quote.Rate != 250_000 {
		t.Errorf("got a rate of %d, want 250_000", quote.Rate)
	}

	if quote.MonthlyAmount != 2_00 {
		t.Errorf("got a monthly amount of %s, want 2.00", quote.MonthlyAmount)
	}
}

func TestQuoteForAnUnknownCustomerFails(t *testing.T) {
	_, err := banktest.New(t).ForeignExchange.Quote(request(uuid.New(), 500_00))
	banktest.WantCode(t, err, "customer.notFound")
}

func TestQuoteForACustomerOutsideTheMarketsIsRefused(t *testing.T) {
	fixture := banktest.New(t)
	customer := fixture.NewCustomer(t, func(r *customers.RegisterCustomer) { r.Country = "PT" })
	_, err := fixture.ForeignExchange.Quote(request(customer.ID, 500_00))
	banktest.WantCode(t, err, "customer.notEligible")
}

func TestAnInvalidRequestIsRefused(t *testing.T) {
	_, err := banktest.New(t).ForeignExchange.Quote(request(uuid.New(), 0))
	banktest.WantCode(t, err, "amount.positive")
	if domain.HasCode(err, "customer.notFound") {
		t.Errorf("got %v, want the request refused before the customer is looked up", err)
	}
}

func TestOpenBooksTheContractAndNotifies(t *testing.T) {
	fixture := banktest.New(t)
	customer := fixture.NewCustomer(t)
	contract, err := fixture.ForeignExchange.Open(request(customer.ID, 500_00))
	if err != nil {
		t.Fatal(err)
	}

	if contract.Product != "FOR15" || contract.StartsOn != domain.NewDate(2026, 6, 15) {
		t.Errorf("got %+v, want FOR15 from 2026-06-15", contract)
	}

	account, ok := fixture.AccountRepository.Get(contract.AccountID)
	if !ok || account.Balance() != 498_00 {
		t.Errorf("got account %+v, want a balance of 498.00", account)
	}

	notified := slices.ContainsFunc(fixture.Notifications.Sent(), func(n infrastructure.Notification) bool {
		return n.CustomerID == customer.ID && n.Template == "FOR15.opened"
	})
	if !notified {
		t.Error("the customer was not notified")
	}

	if held := fixture.Contracts["FOR15"].ByCustomer(customer.ID); len(held) != 1 {
		t.Errorf("got %d contracts, want 1", len(held))
	}
}

func TestMonthEndBooksInterestAndFeesForOpenContracts(t *testing.T) {
	fixture := banktest.NewSlow(t)
	customer := fixture.NewCustomer(t)
	if _, err := fixture.ForeignExchange.Open(request(customer.ID, 500_00)); err != nil {
		t.Fatal(err)
	}

	result, err := fixture.ForeignExchange.ApplyMonthEnd(domain.NewDate(2026, 6, 30))
	if err != nil {
		t.Fatal(err)
	}

	if result.Contracts != 1 {
		t.Errorf("got %d contracts, want 1", result.Contracts)
	}

	if result.Credited != 0 || result.Charged != 0 {
		t.Errorf("got %s credited and %s charged, want 0.00 and 0.00", result.Credited, result.Charged)
	}
}
