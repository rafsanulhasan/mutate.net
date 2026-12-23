// Package domain holds the bank's accounts, customers and money.
package domain

import "github.com/google/uuid"

// RiskRating is how closely a customer is watched, from low to high.
type RiskRating int

// The risk ratings.
const (
	RiskLow RiskRating = iota
	RiskMedium
	RiskHigh
	RiskProhibited
)

func (r RiskRating) String() string {
	return [...]string{"Low", "Medium", "High", "Prohibited"}[r]
}

// Segment is the part of the market a customer belongs to.
type Segment int

// The market segments.
const (
	SegmentRetail Segment = iota
	SegmentPremier
	SegmentBusiness
)

func (s Segment) String() string {
	return [...]string{"Retail", "Premier", "Business"}[s]
}

// ProductTier is the terms a customer gets on a product.
type ProductTier int

// The product tiers.
const (
	TierBronze ProductTier = iota
	TierSilver
	TierGold
)

func (t ProductTier) String() string {
	return [...]string{"Bronze", "Silver", "Gold"}[t]
}

// Customer is a customer of the bank.
type Customer struct {
	ID            uuid.UUID
	Name          string
	DateOfBirth   Date
	Country       string
	Risk          RiskRating
	Segment       Segment
	MonthlyIncome Amount
}

// AgeOn counts full years.
func (c Customer) AgeOn(today Date) int {
	age := today.Year() - c.DateOfBirth.Year()
	if c.DateOfBirth > today.AddYears(-age) {
		age--
	}

	return age
}

// IsAdultOn reports whether the customer is 18 or older.
func (c Customer) IsAdultOn(today Date) bool {
	return c.AgeOn(today) >= 18
}

// DisplayName is the name, with a label for businesses.
func (c Customer) DisplayName() string {
	if c.Segment == SegmentBusiness {
		return c.Name + " (business)"
	}

	return c.Name
}
