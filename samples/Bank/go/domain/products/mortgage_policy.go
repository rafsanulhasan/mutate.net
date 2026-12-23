package products

import (
	"slices"

	"example.com/bank/domain"
)

// The ages at which a customer may hold a Mortgage product.
const (
	MortgageMinAge = 21
	MortgageMaxAge = 75
)

var mortgageCountries = []string{"NL", "BE", "DE"}

// MortgagePolicy tells who may hold a Mortgage product, and on which terms.
type MortgagePolicy struct{}

// IsEligible reports whether the customer may hold the product.
func (MortgagePolicy) IsEligible(customer domain.Customer, today domain.Date) bool {
	age := customer.AgeOn(today)
	if age < MortgageMinAge || age > MortgageMaxAge {
		return false
	}

	if customer.Risk == domain.RiskProhibited {
		return false
	}

	return slices.Contains(mortgageCountries, customer.Country)
}

// TierFor is the tier the customer gets for an amount.
func (MortgagePolicy) TierFor(customer domain.Customer, amount domain.Amount) domain.ProductTier {
	switch customer.Segment {
	case domain.SegmentPremier:
		if amount >= 10_000_00 {
			return domain.TierGold
		}

		return domain.TierSilver
	case domain.SegmentBusiness:
		if amount >= 20_000_00 {
			return domain.TierGold
		}

		return domain.TierSilver
	default:
		if amount >= 2_500_00 {
			return domain.TierSilver
		}

		return domain.TierBronze
	}
}

// TierDiscount is the advantage in rate of a tier.
func (MortgagePolicy) TierDiscount(tier domain.ProductTier) domain.Rate {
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
func (MortgagePolicy) NeedsManualReview(customer domain.Customer, amount domain.Amount) bool {
	return customer.Risk == domain.RiskHigh || (customer.Risk == domain.RiskMedium && amount > 30_000_00)
}
