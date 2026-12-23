package products

import (
	"slices"

	"example.com/bank/domain"
)

// The ages at which a customer may hold a Credit Card product.
const (
	CreditCardMinAge = 18
	CreditCardMaxAge = 120
)

var creditCardCountries = []string{"NL", "BE", "DE", "FR", "LU"}

// CreditCardPolicy tells who may hold a Credit Card product, and on which terms.
type CreditCardPolicy struct{}

// IsEligible reports whether the customer may hold the product.
func (CreditCardPolicy) IsEligible(customer domain.Customer, today domain.Date) bool {
	age := customer.AgeOn(today)
	if age < CreditCardMinAge || age > CreditCardMaxAge {
		return false
	}

	if customer.Risk == domain.RiskProhibited {
		return false
	}

	return slices.Contains(creditCardCountries, customer.Country)
}

// TierFor is the tier the customer gets for an amount.
func (CreditCardPolicy) TierFor(customer domain.Customer, amount domain.Amount) domain.ProductTier {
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
func (CreditCardPolicy) TierDiscount(tier domain.ProductTier) domain.Rate {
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
func (CreditCardPolicy) NeedsManualReview(customer domain.Customer, amount domain.Amount) bool {
	return customer.Risk == domain.RiskHigh || (customer.Risk == domain.RiskMedium && amount > 120_000_00)
}
