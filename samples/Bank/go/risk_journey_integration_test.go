package bank_test

import (
	"testing"

	"example.com/bank/application"
	"example.com/bank/domain"
	"example.com/bank/internal/banktest"
)

// What the scoring products and the lenders refuse once they know the customer.

func TestALargeAmountFromANewCustomerAbroadIsBlocked(t *testing.T) {
	tests := []struct {
		code   string
		amount domain.Amount
	}{
		{"PAY8", 10_001_00},
		{"FRA5", 5_001_00},
		{"FOR15", 20_001_00},
		{"COM10", 15_001_00},
	}
	for _, tt := range tests {
		t.Run(tt.code, func(t *testing.T) {
			fixture := banktest.NewEmpty(t)
			customer := fixture.NewCustomer(t, country("BE"))
			_, err := productFor(t, tt.code, fixture).Open(application.ProductRequest{CustomerID: customer.ID, Amount: tt.amount, Currency: "EUR"})
			wantRefusal(t, err, "risk.blocked: Blocked with a score of 80.")
		})
	}
}

func TestAMediumAmountFromANewCustomerIsReviewedUnlessTheProductAllowsMore(t *testing.T) {
	tests := []struct {
		code   string
		amount domain.Amount
	}{
		{"PAY8", 2_501_00},
		{"FRA5", 1_001_00},
		{"FOR15", 5_001_00},
		{"COM10", 3_001_00},
	}
	for _, tt := range tests {
		t.Run(tt.code, func(t *testing.T) {
			fixture := banktest.NewEmpty(t)
			customer := fixture.NewCustomer(t)
			_, err := productFor(t, tt.code, fixture).Open(application.ProductRequest{CustomerID: customer.ID, Amount: tt.amount, Currency: "EUR"})
			if got, want := domain.HasCode(err, "review.required"), tt.code != "FOR15"; got != want {
				t.Errorf("got %v, want a review: %t", err, want)
			}
		})
	}
}

func TestALoanMustFitTheIncome(t *testing.T) {
	tests := []struct {
		code string
		term int
		want string
	}{
		{"MOR8", 60, "A payment of 217.76 is too high for the income."},
		{"PER12", 60, "A payment of 234.23 is too high for the income."},
		{"CAR7", 60, "A payment of 229.21 is too high for the income."},
		{"CRE10", 36, "A payment of 415.40 is too high for the income."},
	}
	for _, tt := range tests {
		t.Run(tt.code, func(t *testing.T) {
			fixture := banktest.NewEmpty(t)
			customer := fixture.NewCustomer(t, income(400_00))
			_, err := productFor(t, tt.code, fixture).Open(application.ProductRequest{CustomerID: customer.ID, Amount: 12_000_00, TermMonths: tt.term, Currency: "EUR"})
			wantRefusal(t, err, "loan.unaffordable: "+tt.want)
		})
	}
}
