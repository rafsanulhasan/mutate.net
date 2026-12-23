package bank_test

import (
	"strings"
	"testing"

	"example.com/bank/application"
	"example.com/bank/application/carloan"
	"example.com/bank/application/checking"
	"example.com/bank/application/compliance"
	"example.com/bank/application/creditcard"
	"example.com/bank/application/foreignexchange"
	"example.com/bank/application/fraud"
	"example.com/bank/application/mortgage"
	"example.com/bank/application/payments"
	"example.com/bank/application/personalloan"
	"example.com/bank/application/rewards"
	"example.com/bank/application/savings"
	"example.com/bank/application/termdeposit"
	"example.com/bank/domain"
	"example.com/bank/internal/banktest"
)

// service is what every product offers.
type service interface {
	application.MonthEndParticipant
	Open(request application.ProductRequest) (application.ProductContract, error)
	Portfolio() domain.Amount
	TierMix() map[domain.ProductTier]int
}

// view has the fields of every product's view.
type view struct {
	Reference string
	Amount    string
	Rate      string
	Tier      string
	Term      string
	Status    string
}

// product is one product through its public services, so that a journey can be told once and run for all twelve.
type product struct {
	service
	views func(contracts []application.ProductContract, today domain.Date) []view
}

func productFor(t *testing.T, code string, fixture *banktest.Fixture) product {
	t.Helper()
	switch code {
	case savings.ProductCode:
		return product{fixture.Savings, viewsOf(savings.ToViews)}
	case checking.ProductCode:
		return product{fixture.Checking, viewsOf(checking.ToViews)}
	case termdeposit.ProductCode:
		return product{fixture.TermDeposit, viewsOf(termdeposit.ToViews)}
	case rewards.ProductCode:
		return product{fixture.Rewards, viewsOf(rewards.ToViews)}
	case mortgage.ProductCode:
		return product{fixture.Mortgage, viewsOf(mortgage.ToViews)}
	case personalloan.ProductCode:
		return product{fixture.PersonalLoan, viewsOf(personalloan.ToViews)}
	case carloan.ProductCode:
		return product{fixture.CarLoan, viewsOf(carloan.ToViews)}
	case creditcard.ProductCode:
		return product{fixture.CreditCard, viewsOf(creditcard.ToViews)}
	case payments.ProductCode:
		return product{fixture.Payments, viewsOf(payments.ToViews)}
	case fraud.ProductCode:
		return product{fixture.Fraud, viewsOf(fraud.ToViews)}
	case foreignexchange.ProductCode:
		return product{fixture.ForeignExchange, viewsOf(foreignexchange.ToViews)}
	case compliance.ProductCode:
		return product{fixture.Compliance, viewsOf(compliance.ToViews)}
	default:
		t.Fatalf("no product %s", code)
		return product{}
	}
}

func viewsOf[V ~struct {
	Reference string
	Amount    string
	Rate      string
	Tier      string
	Term      string
	Status    string
}](toViews func([]application.ProductContract, domain.Date) []V) func([]application.ProductContract, domain.Date) []view {
	return func(contracts []application.ProductContract, today domain.Date) []view {
		var views []view
		for _, v := range toViews(contracts, today) {
			views = append(views, view(v))
		}

		return views
	}
}

// show is the contracts as customers see them, a line each.
func (p product) show(today domain.Date, contracts ...application.ProductContract) []string {
	var lines []string
	for _, v := range p.views(contracts, today) {
		lines = append(lines, strings.Join([]string{v.Reference, v.Amount, v.Rate, v.Tier, v.Term, v.Status}, " | "))
	}

	return lines
}
