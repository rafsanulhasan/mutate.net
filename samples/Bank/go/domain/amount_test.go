package domain_test

import (
	"fmt"
	"testing"

	"example.com/bank/domain"
)

func TestDivRoundRoundsHalfToEven(t *testing.T) {
	tests := []struct{ dividend, divisor, want int64 }{
		{0, 7, 0},
		{12, 4, 3},
		{7, 3, 2},
		{8, 3, 3},
		{5, 2, 2},
		{7, 2, 4},
		{-5, 2, -2},
		{-7, 2, -4},
		{-7, 3, -2},
		{-8, 3, -3},
	}
	for _, tt := range tests {
		t.Run(fmt.Sprintf("%d by %d", tt.dividend, tt.divisor), func(t *testing.T) {
			if got := domain.DivRound(tt.dividend, tt.divisor); got != tt.want {
				t.Errorf("got %d, want %d", got, tt.want)
			}
		})
	}
}

func TestAmountsAsText(t *testing.T) {
	tests := []struct {
		amount        domain.Amount
		text, grouped string
	}{
		{0, "0.00", "0.00"},
		{5, "0.05", "0.05"},
		{-5, "-0.05", "-0.05"},
		{999_99, "999.99", "999.99"},
		{1_000_00, "1000.00", "1,000.00"},
		{-100_000_00, "-100000.00", "-100,000.00"},
		{1_234_567_89, "1234567.89", "1,234,567.89"},
	}
	for _, tt := range tests {
		t.Run(tt.text, func(t *testing.T) {
			if got := tt.amount.String(); got != tt.text {
				t.Errorf("String: got %q, want %q", got, tt.text)
			}

			if got := tt.amount.Grouped(); got != tt.grouped {
				t.Errorf("Grouped: got %q, want %q", got, tt.grouped)
			}
		})
	}
}

func TestRatesAsPercentRoundHalfAwayFromZero(t *testing.T) {
	tests := []struct {
		rate domain.Rate
		want string
	}{
		{42_500, "4.25 %"},
		{16_250, "1.63 %"},
		{20_250, "2.03 %"},
		{-16_250, "-1.63 %"},
		{domain.RateScale, "100.00 %"},
	}
	for _, tt := range tests {
		t.Run(tt.want, func(t *testing.T) {
			if got := tt.rate.Percent(); got != tt.want {
				t.Errorf("got %q, want %q", got, tt.want)
			}
		})
	}
}
