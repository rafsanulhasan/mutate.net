package termdeposit_test

import (
	"fmt"
	"testing"

	"example.com/bank/application/termdeposit"
	"example.com/bank/domain"
)

var calculator termdeposit.Calculator

func TestAnnualRateFollowsTheBalanceTiers(t *testing.T) {
	tests := []struct {
		balance domain.Amount
		tenure  int
		want    domain.Rate
	}{
		{9_999_00, 0, 25_000},
		{10_000_00, 12, 27_500},
		{100_000_00, 30, 32_500},
		{200_000_00, 36, 32_500},
	}
	for _, tt := range tests {
		t.Run(fmt.Sprintf("%s for %d months", tt.balance, tt.tenure), func(t *testing.T) {
			if got := calculator.AnnualRate(tt.balance, tt.tenure); got != tt.want {
				t.Errorf("got %d, want %d", got, tt.want)
			}
		})
	}
}

func TestMonthlyInterestIsRoundedToCents(t *testing.T) {
	tests := []struct {
		balance domain.Amount
		tenure  int
		want    domain.Amount
	}{
		{0, 0, 0},
		{10_500_00, 0, 24_06},
		{101_000_00, 30, 273_54},
	}
	for _, tt := range tests {
		t.Run(fmt.Sprintf("%s for %d months", tt.balance, tt.tenure), func(t *testing.T) {
			if got := calculator.MonthlyInterest(tt.balance, tt.tenure); got != tt.want {
				t.Errorf("got %s, want %s", got, tt.want)
			}
		})
	}
}

func TestFeeChargesLowBalancesAndExtraTransactionsUpToTheCap(t *testing.T) {
	tests := []struct {
		balance      domain.Amount
		transactions int
		want         domain.Amount
	}{
		{-1_00, 3, 15_00},
		{0, 0, 0},
		{10_00, 1000, 50_00},
	}
	for _, tt := range tests {
		t.Run(fmt.Sprintf("%s with %d transactions", tt.balance, tt.transactions), func(t *testing.T) {
			if got := calculator.Fee(tt.balance, tt.transactions); got != tt.want {
				t.Errorf("got %s, want %s", got, tt.want)
			}
		})
	}
}

func TestProjectionCompoundsInterestLessFees(t *testing.T) {
	if got, want := calculator.Project(10_000_00, 12, 0), domain.Amount(10_278_49); got != want {
		t.Errorf("got %s, want %s", got, want)
	}
}

func TestInterestScheduleHasALinePerMonth(t *testing.T) {
	schedule := calculator.InterestSchedule(100_000_00, 3, 23)
	if len(schedule) != 3 {
		t.Fatalf("got %d lines, want 3", len(schedule))
	}

	if schedule[0] != 250_00 || schedule[2] < schedule[0] {
		t.Errorf("got %v, want a first month of 250.00 and no less in the third", schedule)
	}
}
