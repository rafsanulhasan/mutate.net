package checking

import "example.com/bank/domain"

// The interest and fees of the product.
const (
	BaseRate          domain.Rate   = 1_000 // 0.10 %
	RateCap           domain.Rate   = 5_000 // 0.50 %
	MonthlyFee        domain.Amount = 7_50
	MinimumBalance    domain.Amount = 500_00
	FreeTransactions                = 20
	PerTransactionFee domain.Amount = 10
	FeeCap            domain.Amount = 25_00
)

// Calculator works out the interest and fees of the Checking product.
type Calculator struct{}

// AnnualRate follows the balance and how long the contract has run.
func (Calculator) AnnualRate(balance domain.Amount, tenureMonths int) domain.Rate {
	rate := BaseRate
	if balance >= 25_000_00 {
		rate += 1_500 // 0.15 %
	} else if balance >= 2_500_00 {
		rate += 500 // 0.05 %
	}

	if tenureMonths > 24 {
		rate += 2_500 // 0.25 %
	}

	return min(rate, RateCap)
}

// MonthlyInterest is the interest of one month, rounded to cents.
func (c Calculator) MonthlyInterest(balance domain.Amount, tenureMonths int) domain.Amount {
	if balance <= 0 {
		return 0
	}

	rate := c.AnnualRate(balance, tenureMonths)
	return domain.Amount(domain.DivRound(int64(balance)*int64(rate), 12*domain.RateScale))
}

// Fee charges low balances and extra transactions, up to the cap.
func (Calculator) Fee(balance domain.Amount, transactions int) domain.Amount {
	var fee domain.Amount
	if balance < MinimumBalance {
		fee = MonthlyFee
	}

	extra := max(0, transactions-FreeTransactions)
	fee += domain.Amount(extra) * PerTransactionFee
	return min(fee, FeeCap)
}

// Project is the balance after some months of interest and fees, without transactions.
func (c Calculator) Project(balance domain.Amount, months, tenureMonths int) domain.Amount {
	projected := balance
	for month := 0; month < months; month++ {
		projected += c.MonthlyInterest(projected, tenureMonths+month) - c.Fee(projected, 0)
	}

	return projected
}

// InterestSchedule is the interest of each month on an unchanged balance.
func (c Calculator) InterestSchedule(balance domain.Amount, months, tenureMonths int) []domain.Amount {
	schedule := make([]domain.Amount, months)
	for month := range schedule {
		schedule[month] = c.MonthlyInterest(balance, tenureMonths+month)
	}

	return schedule
}
