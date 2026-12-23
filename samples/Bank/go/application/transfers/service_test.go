package transfers_test

import (
	"testing"

	"github.com/google/uuid"

	"example.com/bank/application/customers"
	"example.com/bank/application/transfers"
	"example.com/bank/domain"
	"example.com/bank/internal/banktest"
)

// openPair makes a bank with two more accounts of one customer, the first one funded.
func openPair(t *testing.T, fromCurrency, toCurrency string, balance domain.Amount, changes ...func(*customers.RegisterCustomer)) (fixture *banktest.Fixture, from, to *domain.Account) {
	t.Helper()
	fixture = banktest.New(t)
	customer := fixture.NewCustomer(t, changes...)
	from = fixture.NewAccount(t, customer.ID, fromCurrency, balance, 0)
	to = fixture.NewAccount(t, customer.ID, toCurrency, 0, 0)
	return fixture, from, to
}

func wantBalance(t *testing.T, account *domain.Account, want domain.Amount) {
	t.Helper()
	if account.Balance() != want {
		t.Errorf("got a balance of %s, want %s", account.Balance(), want)
	}
}

func TestATransferMovesTheAmount(t *testing.T) {
	fixture, from, to := openPair(t, "EUR", "EUR", 1_000_00)
	receipt, err := fixture.Transfers.Transfer(transfers.Request{From: from.ID, To: to.ID, Amount: 300_00, Reference: "rent"})
	if err != nil {
		t.Fatal(err)
	}

	wantBalance(t, from, 700_00)
	wantBalance(t, to, 300_00)
	if receipt.Fee != 0 || receipt.Rate != domain.RateScale {
		t.Errorf("got %+v, want no fee and a rate of 1", receipt)
	}
}

func TestInstantTransfersCostAFee(t *testing.T) {
	fixture, from, to := openPair(t, "EUR", "EUR", 1_000_00)
	receipt, err := fixture.Transfers.Transfer(transfers.Request{From: from.ID, To: to.ID, Amount: 100_00, Reference: "now", Instant: true})
	if err != nil {
		t.Fatal(err)
	}

	if receipt.Fee != 50 {
		t.Errorf("got a fee of %s, want 0.50", receipt.Fee)
	}

	wantBalance(t, from, 899_50)
}

func TestCrossCurrencyTransfersConvertAndCharge(t *testing.T) {
	tests := []struct {
		from, to              string
		amount, credited, fee domain.Amount
	}{
		{"EUR", "USD", 1_000_00, 1_086_96, 2_50},
		{"GBP", "EUR", 200_00, 234_00, 2_00},
		{"EUR", "JPY", 100_00, 16_393_00, 2_00},
	}
	for _, tt := range tests {
		t.Run(tt.from+" to "+tt.to, func(t *testing.T) {
			fixture, from, to := openPair(t, tt.from, tt.to, 5_000_00)
			receipt, err := fixture.Transfers.Transfer(transfers.Request{From: from.ID, To: to.ID, Amount: tt.amount, Reference: "fx"})
			if err != nil {
				t.Fatal(err)
			}

			wantBalance(t, to, tt.credited)
			if receipt.Fee != tt.fee {
				t.Errorf("got a fee of %s, want %s", receipt.Fee, tt.fee)
			}
		})
	}
}

func TestAReferenceIsRequired(t *testing.T) {
	tests := []struct{ name, reference string }{
		{"empty", ""},
		{"blank", "   "},
	}
	for _, tt := range tests {
		t.Run(tt.name, func(t *testing.T) {
			fixture, from, to := openPair(t, "EUR", "EUR", 0)
			_, err := fixture.Transfers.Transfer(transfers.Request{From: from.ID, To: to.ID, Amount: 1_00, Reference: tt.reference})
			banktest.WantCode(t, err, "reference.invalid")
		})
	}
}

func TestSameAccountUnknownAccountAndInsufficientFundsAreRefused(t *testing.T) {
	fixture, from, to := openPair(t, "EUR", "EUR", 50_00)
	_, err := fixture.Transfers.Transfer(transfers.Request{From: from.ID, To: from.ID, Amount: 1_00, Reference: "x"})
	banktest.WantCode(t, err, "transfer.sameAccount")
	_, err = fixture.Transfers.Transfer(transfers.Request{From: from.ID, To: uuid.New(), Amount: 1_00, Reference: "x"})
	banktest.WantCode(t, err, "account.notFound")
	_, err = fixture.Transfers.Transfer(transfers.Request{From: from.ID, To: to.ID, Amount: 50_01, Reference: "x"})
	banktest.WantCode(t, err, "funds.insufficient")
	_, err = fixture.Transfers.Transfer(transfers.Request{From: from.ID, To: to.ID, Amount: 0, Reference: "x"})
	banktest.WantCode(t, err, "amount.positive")
}

func TestAnAmountThatConvertsToNothingIsRefused(t *testing.T) {
	fixture, from, to := openPair(t, "JPY", "EUR", 100_00)
	_, err := fixture.Transfers.Transfer(transfers.Request{From: from.ID, To: to.ID, Amount: 50, Reference: "fx"})
	banktest.WantCode(t, err, "amount.tooSmall")
	wantBalance(t, from, 100_00)
}

func TestLargeTransfersOfHighRiskCustomersNeedReview(t *testing.T) {
	fixture, from, to := openPair(t, "EUR", "EUR", 20_000_00, func(r *customers.RegisterCustomer) {
		r.Country = "PT"
		r.MonthlyIncome = 0
	})
	_, err := fixture.Transfers.Transfer(transfers.Request{From: from.ID, To: to.ID, Amount: 15_000_00, Reference: "big"})
	banktest.WantCode(t, err, "transfer.review")
	if _, err = fixture.Transfers.Transfer(transfers.Request{From: from.ID, To: to.ID, Amount: 14_999_00, Reference: "big"}); err != nil {
		t.Errorf("got %v for a smaller transfer, want it to succeed", err)
	}
}

func TestABatchRunsInstantTransfersFirstAndSmallestFirst(t *testing.T) {
	fixture, from, to := openPair(t, "EUR", "EUR", 100_00)
	outcomes := fixture.Transfers.Batch([]transfers.Request{
		{From: from.ID, To: to.ID, Amount: 60_00, Reference: "a"},
		{From: from.ID, To: to.ID, Amount: 30_00, Reference: "b", Instant: true},
		{From: from.ID, To: to.ID, Amount: 50_00, Reference: "c"},
	})
	if len(outcomes) != 3 || outcomes[0].Err != nil || outcomes[1].Err != nil || outcomes[2].Err == nil {
		t.Errorf("got %+v, want two transfers and then an error", outcomes)
	}

	wantBalance(t, from, 19_50)
}
