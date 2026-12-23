package termdeposit_test

import (
	"slices"
	"strings"
	"testing"

	"github.com/google/uuid"

	"example.com/bank/application"
	"example.com/bank/application/termdeposit"
	"example.com/bank/domain"
)

func codes(errs domain.Errors) []string {
	var result []string
	for _, err := range errs {
		result = append(result, err.Code)
	}

	return result
}

func TestACompleteRequestIsValid(t *testing.T) {
	request := application.ProductRequest{CustomerID: uuid.New(), Amount: 2_000_00, TermMonths: 12, Currency: "EUR"}
	if errs := termdeposit.NewValidator().Validate(request); len(errs) != 0 {
		t.Errorf("got %q, want no errors", codes(errs))
	}
}

func TestABrokenRuleIsReportedByCode(t *testing.T) {
	tests := []struct {
		amount   domain.Amount
		term     int
		currency string
		code     string
	}{
		{0, 12, "EUR", "amount.positive"},
		{2_000_001_00, 12, "EUR", "amount.max"},
		{100_00, 121, "EUR", "term.range"},
		{100_00, 12, "XYZ", "currency.unsupported"},
	}
	for _, tt := range tests {
		t.Run(tt.code, func(t *testing.T) {
			request := application.ProductRequest{CustomerID: uuid.New(), Amount: tt.amount, TermMonths: tt.term, Currency: tt.currency}
			if got := codes(termdeposit.NewValidator().Validate(request)); !slices.Equal(got, []string{tt.code}) {
				t.Errorf("got %q, want only %q", got, tt.code)
			}
		})
	}
}

func TestMissingCustomerAndLongPurposeAreBothReported(t *testing.T) {
	request := application.ProductRequest{Amount: 2_000_00, TermMonths: 12, Currency: "EUR", Purpose: strings.Repeat("x", 201)}
	got := codes(termdeposit.NewValidator().Validate(request))
	if want := []string{"customer.required", "purpose.length"}; !slices.Equal(got, want) {
		t.Errorf("got %q, want %q", got, want)
	}
}
