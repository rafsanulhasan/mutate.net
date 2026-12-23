package products

import (
	"slices"

	"example.com/bank/domain"
)

// The ages at which a customer may hold a Payments product.
const (
	PaymentsMinAge = 16
	PaymentsMaxAge = 120
)

var paymentsCountries = []string{"NL", "BE", "DE", "FR", "LU", "IT"}

// PaymentsPolicy tells who may hold a Payments product, and on which terms.
type PaymentsPolicy struct{}

// IsEligible reports whether the customer may hold the product.
func (PaymentsPolicy) IsEligible(customer domain.Customer, today domain.Date) bool {
	age := customer.AgeOn(today)
	if age < PaymentsMinAge || age > PaymentsMaxAge {
		return false
	}

	if customer.Risk == domain.RiskProhibited {
		return false
	}

	return slices.Contains(paymentsCountries, customer.Country)
}

// TierFor is the tier the customer gets for an amount.
func (PaymentsPolicy) TierFor(customer domain.Customer, amount domain.Amount) domain.ProductTier {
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
func (PaymentsPolicy) TierDiscount(tier domain.ProductTier) domain.Rate {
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
func (PaymentsPolicy) NeedsManualReview(customer domain.Customer, amount domain.Amount) bool {
	return customer.Risk == domain.RiskHigh || (customer.Risk == domain.RiskMedium && amount > 30_000_00)
}
