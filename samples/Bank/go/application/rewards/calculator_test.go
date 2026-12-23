package rewards_test

import (
	"fmt"
	"testing"

	"example.com/bank/application/rewards"
	"example.com/bank/domain"
)

var calculator rewards.Calculator

func TestAnnualRateFollowsTheBalanceTiers(t *testing.T) {
	tests := []struct {
		balance domain.Amount
		tenure  int
		want    domain.Rate
	}{
		{999_00, 0, 5_000},
		{1_000_00, 12, 7_000},
		{10_000_00, 30, 10_000},
		{20_000_00, 36, 10_000},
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
		{1_500_00, 0, 88},
		{11_000_00, 30, 9_17},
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
		{249_00, 13, 2_15},
		{250_00, 10, 0},
		{260_00, 1010, 6_00},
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
	if got, want := calculator.Project(1_000_00, 12, 0), domain.Amount(1_007_03); got != want {
		t.Errorf("got %s, want %s", got, want)
	}
}

func TestInterestScheduleHasALinePerMonth(t *testing.T) {
	schedule := calculator.InterestSchedule(10_000_00, 3, 23)
	if len(schedule) != 3 {
		t.Fatalf("got %d lines, want 3", len(schedule))
	}

	if schedule[0] != 7_08 || schedule[2] < schedule[0] {
		t.Errorf("got %v, want a first month of 7.08 and no less in the third", schedule)
	}
}
