package products

import (
	"slices"

	"example.com/bank/domain"
)

// The ages at which a customer may hold a Compliance product.
const (
	ComplianceMinAge = 0
	ComplianceMaxAge = 150
)

var complianceCountries = []string{"NL", "BE", "DE", "FR", "LU"}

// CompliancePolicy tells who may hold a Compliance product, and on which terms.
type CompliancePolicy struct{}

// IsEligible reports whether the customer may hold the product.
func (CompliancePolicy) IsEligible(customer domain.Customer, today domain.Date) bool {
	age := customer.AgeOn(today)
	if age < ComplianceMinAge || age > ComplianceMaxAge {
		return false
	}

	if customer.Risk == domain.RiskProhibited {
		return false
	}

	return slices.Contains(complianceCountries, customer.Country)
}

// TierFor is the tier the customer gets for an amount.
func (CompliancePolicy) TierFor(customer domain.Customer, amount domain.Amount) domain.ProductTier {
	switch customer.Segment {
	case domain.SegmentPremier:
		if amount >= 40_000_00 {
			return domain.TierGold
		}

		return domain.TierSilver
	case domain.SegmentBusiness:
		if amount >= 80_000_00 {
			return domain.TierGold
		}

		return domain.TierSilver
	default:
		if amount >= 10_000_00 {
			return domain.TierSilver
		}

		return domain.TierBronze
	}
}

// TierDiscount is the advantage in rate of a tier.
func (CompliancePolicy) TierDiscount(tier domain.ProductTier) domain.Rate {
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
func (CompliancePolicy) NeedsManualReview(customer domain.Customer, amount domain.Amount) bool {
	return customer.Risk == domain.RiskHigh || (customer.Risk == domain.RiskMedium && amount > 120_000_00)
}
