package foreignexchange

import (
	"cmp"
	"fmt"
	"slices"
	"strings"

	"example.com/bank/application"
	"example.com/bank/domain"
)

// View is a contract as text, for a screen or a letter.
type View struct {
	Reference string
	Amount    string
	Rate      string
	Tier      string
	Term      string
	Status    string
}

// ToView writes out a contract as it stands today.
func ToView(contract application.ProductContract, today domain.Date) View {
	var term string
	switch months := contract.TermMonths; {
	case months == 0:
		term = "open-ended"
	case months == 1:
		term = "1 month"
	case months < 12:
		term = fmt.Sprintf("%d months", months)
	case months%12 == 0:
		term = fmt.Sprintf("%d years", months/12)
	default:
		term = fmt.Sprintf("%d years %d months", months/12, months%12)
	}

	var status string
	switch {
	case contract.IsActiveOn(today):
		status = "active"
	case today < contract.StartsOn:
		status = "pending"
	default:
		status = "ended"
	}

	return View{
		Reference: ProductCode + "-" + strings.ToUpper(contract.ID.String()[:8]),
		Amount:    contract.Amount.Grouped(),
		Rate:      contract.Rate.Percent(),
		Tier:      strings.ToLower(contract.Tier.String()),
		Term:      term,
		Status:    status,
	}
}

// ToViews writes out contracts, the largest first.
func ToViews(contracts []application.ProductContract, today domain.Date) []View {
	ordered := slices.Clone(contracts)
	slices.SortStableFunc(ordered, func(a, b application.ProductContract) int {
		return cmp.Or(cmp.Compare(b.Amount, a.Amount), cmp.Compare(a.StartsOn, b.StartsOn))
	})

	views := make([]View, len(ordered))
	for i, contract := range ordered {
		views[i] = ToView(contract, today)
	}

	return views
}
