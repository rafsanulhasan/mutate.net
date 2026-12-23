package personalloan

import (
	"math"

	"example.com/bank/domain"
)

// The pricing and affordability limits of the product.
const (
	BaseAPR        domain.Rate = 69_000  // 6.90 %
	MinAPR         domain.Rate = 45_000  // 4.50 %
	MaxAPR         domain.Rate = 160_000 // 16.00 %
	LongTermMonths             = 60
	MaxDebtRatio   domain.Rate = 250_000 // 25.00 %
)

// AmortizationLine is one month of a repayment schedule.
type AmortizationLine struct {
	Month     int
	Payment   domain.Amount
	Interest  domain.Amount
	Principal domain.Amount
	Remaining domain.Amount
}

// Calculator works out the pricing and affordability of the Personal Loan product.
type Calculator struct{}

// APR adds margins for the risk and a long term, within bounds.
func (Calculator) APR(risk domain.RiskRating, months int) domain.Rate {
	apr := BaseAPR
	switch risk {
	case domain.RiskLow:
	case domain.RiskMedium:
		apr += 15_000 // 1.50 %
	case domain.RiskHigh:
		apr += 40_000 // 4.00 %
	default:
		apr += 80_000 // 8.00 %
	}

	if months > LongTermMonths {
		apr += 5_000 // 0.50 %
	}

	return min(max(apr, MinAPR), MaxAPR)
}

// MonthlyPayment is the level payment that pays off the principal, rounded to cents.
func (Calculator) MonthlyPayment(principal domain.Amount, months int, annualRate domain.Rate) domain.Amount {
	if principal <= 0 || months <= 0 {
		return 0
	}

	if annualRate == 0 {
		return domain.Amount(domain.DivRound(int64(principal), int64(months)))
	}

	// The annuity factor is no exact number of anything, so it is the one figure in floating point.
	r := float64(annualRate) / domain.RateScale / 12
	factor := 1.0
	for i := 0; i < months; i++ {
		factor *= 1 + r
	}

	return domain.Amount(math.RoundToEven(float64(principal) * r * factor / (factor - 1)))
}

// TotalInterest is what the loan costs over its term.
func (c Calculator) TotalInterest(principal domain.Amount, months int, annualRate domain.Rate) domain.Amount {
	return c.MonthlyPayment(principal, months, annualRate)*domain.Amount(months) - principal
}

// IsAffordable compares the payment with the income. It multiplies out payment / income <= MaxDebtRatio, to be exact.
func (Calculator) IsAffordable(payment, monthlyIncome domain.Amount) bool {
	return monthlyIncome > 0 && int64(payment)*domain.RateScale <= int64(monthlyIncome)*int64(MaxDebtRatio)
}

// Schedule splits each payment in interest and principal; the last one pays off what remains.
func (c Calculator) Schedule(principal domain.Amount, months int, annualRate domain.Rate) []AmortizationLine {
	lines := make([]AmortizationLine, 0, months)
	payment := c.MonthlyPayment(principal, months, annualRate)
	remaining := principal
	for month := 1; month <= months; month++ {
		interest := domain.Amount(domain.DivRound(int64(remaining)*int64(annualRate), 12*domain.RateScale))
		part := payment - interest
		if month == months {
			part = remaining
		}

		remaining -= part
		lines = append(lines, AmortizationLine{month, part + interest, interest, part, remaining})
	}

	return lines
}
