package domain_test

import (
	"errors"
	"fmt"
	"strings"
	"testing"

	"github.com/google/uuid"

	"example.com/bank/domain"
)

func TestAgeCountsFullYears(t *testing.T) {
	tests := []struct {
		born domain.Date
		age  int
	}{
		{domain.NewDate(2000, 6, 15), 26},
		{domain.NewDate(2000, 6, 16), 25},
		{domain.NewDate(2008, 6, 15), 18},
		{domain.NewDate(2008, 6, 16), 17},
	}
	today := domain.NewDate(2026, 6, 15)
	for _, tt := range tests {
		t.Run(tt.born.String(), func(t *testing.T) {
			customer := domain.Customer{ID: uuid.New(), Name: "A", DateOfBirth: tt.born, Country: "NL"}
			if got := customer.AgeOn(today); got != tt.age {
				t.Errorf("got %d, want %d", got, tt.age)
			}

			if got, want := customer.IsAdultOn(today), tt.age >= 18; got != want {
				t.Errorf("got adult %t, want %t", got, want)
			}
		})
	}
}

func TestBusinessCustomersAreLabelled(t *testing.T) {
	customer := domain.Customer{ID: uuid.New(), Name: "Acme", DateOfBirth: domain.NewDate(2000, 1, 1), Country: "NL", Segment: domain.SegmentBusiness}
	if got := customer.DisplayName(); got != "Acme (business)" {
		t.Errorf("got %q, want Acme (business)", got)
	}
}

func TestIBANRoundTrip(t *testing.T) {
	tests := []struct {
		country, bank string
		number        int64
	}{
		{"NL", "ABNA", 417164300},
		{"DE", "DEUT", 123456789},
	}
	for _, tt := range tests {
		t.Run(tt.country, func(t *testing.T) {
			iban := domain.NewIBAN(tt.country, tt.bank, tt.number)
			if !strings.HasPrefix(iban, tt.country) || !domain.IsValidIBAN(iban) {
				t.Errorf("got %q, want a valid number from %s", iban, tt.country)
			}

			start, wrong := iban[:len(iban)-1], "0"
			if strings.HasSuffix(iban, "0") {
				wrong = "1"
			}

			if domain.IsValidIBAN(start + wrong) {
				t.Errorf("%q is valid, want a wrong digit noticed", start+wrong)
			}
		})
	}
}

func TestInvalidIBANs(t *testing.T) {
	for _, iban := range []string{"", "NL12", "NL91 ABNA 0417 1643 0!"} {
		t.Run(iban, func(t *testing.T) {
			if domain.IsValidIBAN(iban) {
				t.Errorf("%q is valid, want it refused", iban)
			}
		})
	}
}

func TestResultsCarryErrors(t *testing.T) {
	failed := fmt.Errorf("doubling: %w", domain.NotFound("thing"))
	if !domain.HasCode(failed, "thing.notFound") {
		t.Errorf("got %v, want thing.notFound", failed)
	}

	if domain.HasCode(nil, "thing.notFound") || domain.HasCode(errors.New("other"), "thing.notFound") {
		t.Error("want no code without an error of the bank")
	}
}
