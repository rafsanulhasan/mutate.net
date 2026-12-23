package products

import (
	"slices"

	"example.com/bank/domain"
)

// The ages at which a customer may hold a Personal Loan product.
const (
	PersonalLoanMinAge = 18
	PersonalLoanMaxAge = 80
)

var personalLoanCountries = []string{"NL", "BE", "DE", "FR"}

// PersonalLoanPolicy tells who may hold a Personal Loan product, and on which terms.
type PersonalLoanPolicy struct{}

// IsEligible reports whether the customer may hold the product.
func (PersonalLoanPolicy) IsEligible(customer domain.Customer, today domain.Date) bool {
	age := customer.AgeOn(today)
	if age < PersonalLoanMinAge || age > PersonalLoanMaxAge {
		return false
	}

	if customer.Risk == domain.RiskProhibited {
		return false
	}

	return slices.Contains(personalLoanCountries, customer.Country)
}

// TierFor is the tier the customer gets for an amount.
func (PersonalLoanPolicy) TierFor(customer domain.Customer, amount domain.Amount) domain.ProductTier {
	switch customer.Segment {
	case domain.SegmentPremier:
		if amount >= 20_000_00 {
			return domain.TierGold
		}

		return domain.TierSilver
	case domain.SegmentBusiness:
		if amount >= 40_000_00 {
			return domain.TierGold
		}

		return domain.TierSilver
	default:
		if amount >= 5_000_00 {
			return domain.TierSilver
		}

		return domain.TierBronze
	}
}

// TierDiscount is the advantage in rate of a tier.
func (PersonalLoanPolicy) TierDiscount(tier domain.ProductTier) domain.Rate {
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
func (PersonalLoanPolicy) NeedsManualReview(customer domain.Customer, amount domain.Amount) bool {
	return customer.Risk == domain.RiskHigh || (customer.Risk == domain.RiskMedium && amount > 60_000_00)
}
