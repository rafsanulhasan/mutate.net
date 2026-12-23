package personalloan_test

import (
	"fmt"
	"testing"

	"example.com/bank/application/personalloan"
	"example.com/bank/domain"
)

var calculator personalloan.Calculator

func TestAPRAddsRiskAndLongTermMarginsWithinBounds(t *testing.T) {
	tests := []struct {
		risk   domain.RiskRating
		months int
		want   domain.Rate
	}{
		{domain.RiskLow, 12, 69_000},
		{domain.RiskMedium, 61, 89_000},
		{domain.RiskHigh, 60, 109_000},
		{domain.RiskProhibited, 72, 154_000},
	}
	for _, tt := range tests {
		t.Run(fmt.Sprintf("%s for %d months", tt.risk, tt.months), func(t *testing.T) {
			if got := calculator.APR(tt.risk, tt.months); got != tt.want {
				t.Errorf("got %d, want %d", got, tt.want)
			}
		})
	}
}

func TestMonthlyPaymentAmortizesThePrincipal(t *testing.T) {
	tests := []struct {
		principal domain.Amount
		months    int
		rate      domain.Rate
		want      domain.Amount
	}{
		{10_000_00, 12, 50_000, 856_07},
		{250_000_00, 240, 40_000, 1_514_95},
		{5_000_00, 36, 120_000, 166_07},
	}
	for _, tt := range tests {
		t.Run(fmt.Sprintf("%s over %d months", tt.principal, tt.months), func(t *testing.T) {
			if got := calculator.MonthlyPayment(tt.principal, tt.months, tt.rate); got < tt.want-2 || got > tt.want+2 {
				t.Errorf("got %s, want %s give or take 0.02", got, tt.want)
			}
		})
	}
}

func TestZeroRateSplitsThePrincipalEvenly(t *testing.T) {
	if got := calculator.MonthlyPayment(1_200_00, 12, 0); got != 100_00 {
		t.Errorf("got %s, want 100.00", got)
	}
}

func TestNothingToPayWithoutPrincipalOrTerm(t *testing.T) {
	if got := calculator.MonthlyPayment(0, 12, 50_000); got != 0 {
		t.Errorf("got %s without a principal, want 0.00", got)
	}

	if got := calculator.MonthlyPayment(1_000_00, 0, 50_000); got != 0 {
		t.Errorf("got %s without a term, want 0.00", got)
	}
}

func TestAffordabilityComparesThePaymentWithIncome(t *testing.T) {
	tests := []struct {
		payment domain.Amount
		income  domain.Amount
		want    bool
	}{
		{100_00, 4_000_00, true},
		{1_000_01, 4_000_00, false},
	}
	for _, tt := range tests {
		t.Run(fmt.Sprintf("%s of %s", tt.payment, tt.income), func(t *testing.T) {
			if got := calculator.IsAffordable(tt.payment, tt.income); got != tt.want {
				t.Errorf("got %t, want %t", got, tt.want)
			}
		})
	}
}

func TestSchedulePaysOffTheLoan(t *testing.T) {
	lines := calculator.Schedule(6_000_00, 24, 60_000)
	if len(lines) != 24 {
		t.Fatalf("got %d lines, want 24", len(lines))
	}

	if got := lines[23].Remaining; got != 0 {
		t.Errorf("got %s remaining, want 0.00", got)
	}

	if got := lines[0].Interest; got != 30_00 {
		t.Errorf("got %s interest in the first month, want 30.00", got)
	}

	var principal domain.Amount
	for _, line := range lines {
		principal += line.Principal
	}

	if principal != 6_000_00 {
		t.Errorf("got %s of principal, want 6000.00", principal)
	}
}
