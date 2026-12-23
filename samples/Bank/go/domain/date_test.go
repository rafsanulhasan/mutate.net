package domain_test

import (
	"testing"
	"time"

	"example.com/bank/domain"
)

func TestDateOfAMomentIsItsDayInUTC(t *testing.T) {
	east := time.FixedZone("east", 2*60*60)
	if got, want := domain.DateOf(time.Date(2026, 6, 15, 1, 0, 0, 0, east)), domain.NewDate(2026, 6, 14); got != want {
		t.Errorf("got %s, want %s", got, want)
	}

	if got, want := domain.DateOf(time.Date(1969, 12, 31, 23, 0, 0, 0, time.UTC)), domain.NewDate(1970, 1, 1)-1; got != want {
		t.Errorf("got %s, want %s", got, want)
	}

	if got := domain.MaxDate.String(); got != "9999-12-31" {
		t.Errorf("got %s as the last date, want 9999-12-31", got)
	}
}

func TestMonthsAndYearsEndOnTheLastDay(t *testing.T) {
	tests := []struct{ got, want domain.Date }{
		{domain.NewDate(2026, 1, 31).AddMonths(1), domain.NewDate(2026, 2, 28)},
		{domain.NewDate(2026, 6, 15).AddMonths(-13), domain.NewDate(2025, 5, 15)},
		{domain.NewDate(2024, 2, 29).AddYears(1), domain.NewDate(2025, 2, 28)},
		{domain.NewDate(2024, 2, 29).AddYears(-4), domain.NewDate(2020, 2, 29)},
	}
	for _, tt := range tests {
		t.Run(tt.want.String(), func(t *testing.T) {
			if tt.got != tt.want {
				t.Errorf("got %s, want %s", tt.got, tt.want)
			}
		})
	}
}
