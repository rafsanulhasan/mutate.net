package savings_test

import (
	"fmt"
	"testing"

	"example.com/bank/application/savings"
	"example.com/bank/domain"
)

var calculator savings.Calculator

func TestAnnualRateFollowsTheBalanceTiers(t *testing.T) {
	tests := []struct {
		balance domain.Amount
		tenure  int
		want    domain.Rate
	}{
		{4_999_00, 0, 15_000},
		{5_000_00, 12, 19_000},
		{50_000_00, 30, 26_500},
		{100_000_00, 36, 26_500},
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
		{5_500_00, 0, 8_71},
		{51_000_00, 30, 112_62},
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
		{999_00, 8, 4_75},
		{1_000_00, 5, 0},
		{1_010_00, 1005, 15_00},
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
	if got, want := calculator.Project(5_000_00, 12, 0), domain.Amount(5_095_83); got != want {
		t.Errorf("got %s, want %s", got, want)
	}
}

func TestInterestScheduleHasALinePerMonth(t *testing.T) {
	schedule := calculator.InterestSchedule(50_000_00, 3, 23)
	if len(schedule) != 3 {
		t.Fatalf("got %d lines, want 3", len(schedule))
	}

	if schedule[0] != 100_00 || schedule[2] < schedule[0] {
		t.Errorf("got %v, want a first month of 100.00 and no less in the third", schedule)
	}
}
