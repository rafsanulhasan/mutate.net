package checking_test

import (
	"fmt"
	"testing"

	"example.com/bank/application/checking"
	"example.com/bank/domain"
)

var calculator checking.Calculator

func TestAnnualRateFollowsTheBalanceTiers(t *testing.T) {
	tests := []struct {
		balance domain.Amount
		tenure  int
		want    domain.Rate
	}{
		{2_499_00, 0, 1_000},
		{2_500_00, 12, 1_500},
		{25_000_00, 30, 5_000},
		{50_000_00, 36, 5_000},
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
		{3_000_00, 0, 38},
		{26_000_00, 30, 10_83},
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
		{499_00, 23, 7_80},
		{500_00, 20, 0},
		{510_00, 1020, 25_00},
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
	if got, want := calculator.Project(2_500_00, 12, 0), domain.Amount(2_503_72); got != want {
		t.Errorf("got %s, want %s", got, want)
	}
}

func TestInterestScheduleHasALinePerMonth(t *testing.T) {
	schedule := calculator.InterestSchedule(25_000_00, 3, 23)
	if len(schedule) != 3 {
		t.Fatalf("got %d lines, want 3", len(schedule))
	}

	if schedule[0] != 5_21 || schedule[2] < schedule[0] {
		t.Errorf("got %v, want a first month of 5.21 and no less in the third", schedule)
	}
}
