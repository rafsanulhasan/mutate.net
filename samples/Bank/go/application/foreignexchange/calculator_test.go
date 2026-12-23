package foreignexchange_test

import (
	"fmt"
	"testing"

	"example.com/bank/application"
	"example.com/bank/application/foreignexchange"
	"example.com/bank/domain"
)

var calculator foreignexchange.Calculator

func TestScoreWeighsTheSignals(t *testing.T) {
	tests := []struct {
		signals application.RiskSignals
		want    int
	}{
		{application.RiskSignals{Amount: 100_00, AccountAgeDays: 400}, 0},
		{application.RiskSignals{Amount: 5_001_00, CountryMismatch: true, RecentAttempts: 1, AccountAgeDays: 400}, 45},
		{application.RiskSignals{Amount: 20_001_00, CountryMismatch: true, NewDevice: true, RecentAttempts: 2, AccountAgeDays: 10}, 90},
		{application.RiskSignals{Amount: 20_001_00, CountryMismatch: true, NewDevice: true, RecentAttempts: 9, AccountAgeDays: 1}, 100},
		{application.RiskSignals{Amount: 5_000_00, NewDevice: true, AccountAgeDays: 30}, 10},
	}
	for _, tt := range tests {
		t.Run(fmt.Sprintf("%+v", tt.signals), func(t *testing.T) {
			if got := calculator.Score(tt.signals); got != tt.want {
				t.Errorf("got %d, want %d", got, tt.want)
			}
		})
	}
}

func TestDecisionFollowsTheThresholds(t *testing.T) {
	tests := []struct {
		score int
		want  application.Decision
	}{
		{80, application.DecisionBlock},
		{45, application.DecisionReview},
		{44, application.DecisionApprove},
	}
	for _, tt := range tests {
		t.Run(fmt.Sprint(tt.score), func(t *testing.T) {
			if got := calculator.Decide(tt.score); got != tt.want {
				t.Errorf("got %s, want %s", got, tt.want)
			}
		})
	}
}

func TestFeeHasAFloorACapAndASurcharge(t *testing.T) {
	tests := []struct {
		amount        domain.Amount
		international bool
		want          domain.Amount
	}{
		{100_00, false, 1_00},
		{100_000_00, true, 75_00},
		{5_000_00, false, 20_00},
	}
	for _, tt := range tests {
		t.Run(tt.amount.String(), func(t *testing.T) {
			if got := calculator.Fee(tt.amount, tt.international); got != tt.want {
				t.Errorf("got %s, want %s", got, tt.want)
			}
		})
	}
}

func TestSummaryCountsDecisions(t *testing.T) {
	summary := calculator.Summarize([]application.RiskSignals{
		{Amount: 1_00, AccountAgeDays: 400},
		{Amount: 1_00, AccountAgeDays: 400},
		{Amount: 20_001_00, CountryMismatch: true, NewDevice: true, RecentAttempts: 9, AccountAgeDays: 1},
	})
	if summary[application.DecisionApprove] != 2 || summary[application.DecisionBlock] != 1 {
		t.Errorf("got %v, want 2 approved and 1 blocked", summary)
	}

	if _, ok := summary[application.DecisionReview]; ok {
		t.Errorf("got %v, want no reviews", summary)
	}
}
