package foreignexchange

import (
	"example.com/bank/application"
	"example.com/bank/domain"
)

// The thresholds and charges of the product.
const (
	HighAmount             domain.Amount = 20_000_00
	MediumAmount           domain.Amount = 5_000_00
	ReviewAt                             = 45
	BlockAt                              = 80
	FeeRate                domain.Rate   = 4_000 // 0.40 %
	MinimumFee             domain.Amount = 1_00
	MaximumFee             domain.Amount = 75_00
	InternationalSurcharge domain.Amount = 5_00
)

// Calculator works out the risk score and charges of the Foreign Exchange product.
type Calculator struct{}

// Score weighs the signals, from 0 to 100.
func (Calculator) Score(signals application.RiskSignals) int {
	score := 0
	if signals.Amount > HighAmount {
		score += 30
	} else if signals.Amount > MediumAmount {
		score += 15
	}

	if signals.CountryMismatch {
		score += 25
	}

	if signals.NewDevice {
		score += 10
	}

	score += min(signals.RecentAttempts*5, 20)
	if signals.AccountAgeDays < 30 {
		score += 15
	}

	return min(max(score, 0), 100)
}

// Decide compares a score with the thresholds.
func (Calculator) Decide(score int) application.Decision {
	switch {
	case score >= BlockAt:
		return application.DecisionBlock
	case score >= ReviewAt:
		return application.DecisionReview
	default:
		return application.DecisionApprove
	}
}

// Fee has a floor, a surcharge across borders and a cap.
func (Calculator) Fee(amount domain.Amount, international bool) domain.Amount {
	fee := max(MinimumFee, domain.Amount(domain.DivRound(int64(amount)*int64(FeeRate), domain.RateScale)))
	if international {
		fee += InternationalSurcharge
	}

	return min(fee, MaximumFee)
}

// Summarize counts the decisions over a batch.
func (c Calculator) Summarize(batch []application.RiskSignals) map[application.Decision]int {
	counts := map[application.Decision]int{}
	for _, signals := range batch {
		counts[c.Decide(c.Score(signals))]++
	}

	return counts
}
