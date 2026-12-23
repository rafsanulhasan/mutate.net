package foreignexchange_test

import (
	"testing"

	"github.com/google/uuid"

	"example.com/bank/application"
	"example.com/bank/application/foreignexchange"
	"example.com/bank/domain"
)

var today = domain.NewDate(2026, 6, 15)

func contract(term int, start domain.Date, amount domain.Amount) application.ProductContract {
	return application.ProductContract{
		ID:         uuid.MustParse("01234567-89ab-cdef-0123-456789abcdef"),
		CustomerID: uuid.New(),
		AccountID:  uuid.New(),
		Product:    foreignexchange.ProductCode,
		Amount:     amount,
		TermMonths: term,
		Rate:       42_500,
		Tier:       domain.TierSilver,
		StartsOn:   start,
	}
}

func TestTermIsWrittenOut(t *testing.T) {
	tests := []struct {
		term int
		want string
	}{
		{0, "open-ended"},
		{30, "2 years 6 months"},
	}
	for _, tt := range tests {
		t.Run(tt.want, func(t *testing.T) {
			if got := foreignexchange.ToView(contract(tt.term, today, 1_234_50), today).Term; got != tt.want {
				t.Errorf("got %q, want %q", got, tt.want)
			}
		})
	}
}

func TestViewShowsReferenceAmountAndStatus(t *testing.T) {
	view := foreignexchange.ToView(contract(12, today.AddMonths(-13), 1_234_50), today)
	if view.Reference != "FOR15-01234567" || view.Amount != "1,234.50" || view.Tier != "silver" || view.Status != "ended" {
		t.Errorf("got %+v, want FOR15-01234567, 1,234.50, silver and ended", view)
	}

	if got := foreignexchange.ToView(contract(12, today+1, 1_234_50), today).Status; got != "pending" {
		t.Errorf("got status %q, want pending", got)
	}

	views := foreignexchange.ToViews([]application.ProductContract{contract(0, today, 1_234_50), contract(0, today, 2_000_00)}, today)
	if len(views) != 2 || views[0].Amount != "2,000.00" || views[1].Amount != "1,234.50" {
		t.Errorf("got %+v, want 2,000.00 and 1,234.50", views)
	}
}
