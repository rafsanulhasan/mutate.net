package customers_test

import (
	"fmt"
	"testing"

	"github.com/google/uuid"

	"example.com/bank/application/customers"
	"example.com/bank/domain"
	"example.com/bank/internal/banktest"
)

func registration(name, country string, birthYear int) customers.RegisterCustomer {
	return customers.RegisterCustomer{
		Name:          name,
		DateOfBirth:   domain.NewDate(birthYear, 1, 1),
		Country:       country,
		Segment:       domain.SegmentRetail,
		MonthlyIncome: 1_000_00,
	}
}

func wantRisk(t *testing.T, customer domain.Customer, want domain.RiskRating) {
	t.Helper()
	if customer.Risk != want {
		t.Errorf("got %s risk, want %s", customer.Risk, want)
	}
}

func TestInitialRiskAddsUpPoints(t *testing.T) {
	tests := []struct {
		country string
		segment domain.Segment
		income  domain.Amount
		want    domain.RiskRating
	}{
		{"NL", domain.SegmentRetail, 4_000_00, domain.RiskLow},
		{"NL", domain.SegmentBusiness, 4_000_00, domain.RiskMedium},
		{"PT", domain.SegmentRetail, 4_000_00, domain.RiskMedium},
		{"PT", domain.SegmentBusiness, 0, domain.RiskHigh},
		{"DE", domain.SegmentRetail, 60_000_00, domain.RiskMedium},
		{"LU", domain.SegmentPremier, 0, domain.RiskMedium},
	}
	for _, tt := range tests {
		t.Run(fmt.Sprintf("%s %s %s", tt.country, tt.segment, tt.income), func(t *testing.T) {
			request := customers.RegisterCustomer{Name: "A", DateOfBirth: domain.NewDate(1980, 1, 1), Country: tt.country, Segment: tt.segment, MonthlyIncome: tt.income}
			if got := customers.InitialRisk(request); got != tt.want {
				t.Errorf("got %s, want %s", got, tt.want)
			}
		})
	}
}

func TestInvalidRegistrationsAreRefused(t *testing.T) {
	tests := []struct{ name, country, code string }{
		{"", "NL", "name.required"},
		{"Ann", "nl", "country.format"},
		{"Ann", "XX", "country.sanctioned"},
	}
	for _, tt := range tests {
		t.Run(tt.code, func(t *testing.T) {
			_, err := banktest.New(t).Customers.Register(registration(tt.name, tt.country, 1990))
			banktest.WantCode(t, err, tt.code)
		})
	}
}

func TestABirthDateInTheFutureIsRefused(t *testing.T) {
	_, err := banktest.New(t).Customers.Register(registration("Ann", "NL", 2027))
	banktest.WantCode(t, err, "dob.future")
}

func TestRegistrationTrimsTheNameAndStoresTheCustomer(t *testing.T) {
	fixture := banktest.New(t)
	customer, err := fixture.Customers.Register(registration("  Ann Smit ", "NL", 1990))
	if err != nil {
		t.Fatal(err)
	}

	if customer.Name != "Ann Smit" {
		t.Errorf("got %q, want Ann Smit", customer.Name)
	}

	if _, ok := fixture.CustomerRepository.Get(customer.ID); !ok {
		t.Error("the customer was not stored")
	}
}

func TestRiskReviewRaisesTheRatingOfDeeplyOverdrawnCustomers(t *testing.T) {
	fixture := banktest.New(t)
	customer := fixture.NewCustomer(t, func(r *customers.RegisterCustomer) { r.MonthlyIncome = 100_00 })
	account := fixture.NewAccount(t, customer.ID, "EUR", 0, 1_000_00)
	if _, err := fixture.Accounts.Withdraw(account.ID, 400_00, "x"); err != nil {
		t.Fatal(err)
	}

	reviewed, err := fixture.Customers.ReviewRisk(customer.ID)
	if err != nil {
		t.Fatal(err)
	}

	wantRisk(t, reviewed, domain.RiskMedium)
}

func TestRiskReviewLowersMediumCustomersInGoodStanding(t *testing.T) {
	fixture := banktest.New(t)
	customer := fixture.NewCustomer(t, func(r *customers.RegisterCustomer) { r.Segment = domain.SegmentBusiness })
	wantRisk(t, customer, domain.RiskMedium)
	for _, product := range []string{"CUR", "SAV"} {
		if _, err := fixture.Accounts.Open(customer.ID, product, "EUR", 0); err != nil {
			t.Fatal(err)
		}
	}

	reviewed, err := fixture.Customers.ReviewRisk(customer.ID)
	if err != nil {
		t.Fatal(err)
	}

	wantRisk(t, reviewed, domain.RiskLow)
	_, err = fixture.Customers.ReviewRisk(uuid.New())
	banktest.WantCode(t, err, "customer.notFound")
}
