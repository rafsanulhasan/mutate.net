package monthend_test

import (
	"cmp"
	"errors"
	"slices"
	"testing"
	"time"

	"example.com/bank/application"
	"example.com/bank/application/monthend"
	"example.com/bank/domain"
	"example.com/bank/internal/banktest"
)

func TestMonthEndProcessesEveryProduct(t *testing.T) {
	fixture := banktest.NewEndToEnd(t)
	fixture.CustomerWithEveryProduct(t)
	report, err := fixture.MonthEnd.Run(monthend.LastDayOf(2026, time.June))
	if err != nil {
		t.Fatal(err)
	}

	if len(report.Products) != 12 || report.Contracts() < 12 {
		t.Errorf("got %d products and %d contracts, want 12 and at least 12", len(report.Products), report.Contracts())
	}

	if report.TotalCredited() <= 0 || report.TotalCharged() <= 0 {
		t.Errorf("got %s credited and %s charged, want more than nothing", report.TotalCredited(), report.TotalCharged())
	}

	if _, ok := report.Largest(); !ok {
		t.Error("got no largest product")
	}

	ordered := slices.IsSortedFunc(report.Products, func(a, b application.MonthEndResult) int {
		return cmp.Compare(a.Product, b.Product)
	})
	if !ordered {
		t.Errorf("got %+v, want the products in the order of their codes", report.Products)
	}
}

func TestMonthEndIsRefusedMidMonth(t *testing.T) {
	_, err := banktest.NewEndToEnd(t).MonthEnd.Run(domain.NewDate(2026, 6, 15))
	if !errors.Is(err, monthend.ErrNotLastDay) {
		t.Errorf("got error %v, want %v", err, monthend.ErrNotLastDay)
	}
}

func TestLastDayOfAMonth(t *testing.T) {
	tests := []struct {
		year  int
		month time.Month
		day   int
	}{
		{2026, 2, 28},
		{2028, 2, 29},
		{2026, 12, 31},
	}
	for _, tt := range tests {
		want := domain.NewDate(tt.year, tt.month, tt.day)
		t.Run(want.String(), func(t *testing.T) {
			if got := monthend.LastDayOf(tt.year, tt.month); got != want {
				t.Errorf("got %s, want %s", got, want)
			}
		})
	}
}
