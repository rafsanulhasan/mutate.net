package products

import (
	"slices"

	"example.com/bank/domain"
)

// The ages at which a customer may hold a Term Deposit product.
const (
	TermDepositMinAge = 18
	TermDepositMaxAge = 99
)

var termDepositCountries = []string{"NL", "BE"}

// TermDepositPolicy tells who may hold a Term Deposit product, and on which terms.
type TermDepositPolicy struct{}

// IsEligible reports whether the customer may hold the product.
func (TermDepositPolicy) IsEligible(customer domain.Customer, today domain.Date) bool {
	age := customer.AgeOn(today)
	if age < TermDepositMinAge || age > TermDepositMaxAge {
		return false
	}

	if customer.Risk == domain.RiskProhibited {
		return false
	}

	return slices.Contains(termDepositCountries, customer.Country)
}

// TierFor is the tier the customer gets for an amount.
func (TermDepositPolicy) TierFor(customer domain.Customer, amount domain.Amount) domain.ProductTier {
	switch customer.Segment {
	case domain.SegmentPremier:
		if amount >= 30_000_00 {
			return domain.TierGold
		}

		return domain.TierSilver
	case domain.SegmentBusiness:
		if amount >= 60_000_00 {
			return domain.TierGold
		}

		return domain.TierSilver
	default:
		if amount >= 7_500_00 {
			return domain.TierSilver
		}

		return domain.TierBronze
	}
}

// TierDiscount is the advantage in rate of a tier.
func (TermDepositPolicy) TierDiscount(tier domain.ProductTier) domain.Rate {
	switch tier {
	case domain.TierGold:
		return 10_000 // 1.00 %
	case domain.TierSilver:
		return 5_000 // 0.50 %
	default:
		return 0
	}
}

// NeedsManualReview reports whether someone has to look at the request.
func (TermDepositPolicy) NeedsManualReview(customer domain.Customer, amount domain.Amount) bool {
	return customer.Risk == domain.RiskHigh || (customer.Risk == domain.RiskMedium && amount > 90_000_00)
}
