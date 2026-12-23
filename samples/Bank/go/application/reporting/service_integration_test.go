package reporting_test

import (
	"slices"
	"testing"

	"example.com/bank/application/reporting"
	"example.com/bank/domain"
	"example.com/bank/internal/banktest"
)

func TestReportingShowsExposurePerProductAndRisk(t *testing.T) {
	fixture := banktest.NewEndToEnd(t)
	customer := fixture.CustomerWithEveryProduct(t)

	exposure := fixture.Reporting.Exposure()
	if len(exposure) != 12 {
		t.Errorf("got %d products, want 12", len(exposure))
	}

	for _, line := range exposure {
		if line.Amount <= 0 || line.Contracts <= 0 {
			t.Errorf("got %+v, want contracts with an amount", line)
		}
	}

	if got := fixture.Reporting.ExposureByRisk()[domain.RiskLow]; got <= 0 {
		t.Errorf("got %s at low risk, want more than nothing", got)
	}

	top, err := fixture.Reporting.TopCustomers(3)
	if err != nil {
		t.Fatal(err)
	}

	if len(top) != 3 || top[0].Amount < top[1].Amount {
		t.Errorf("got %+v, want 3 customers, the largest first", top)
	}

	all, err := fixture.Reporting.TopCustomers(1000)
	if err != nil {
		t.Fatal(err)
	}

	if !slices.ContainsFunc(all, func(c reporting.CustomerExposure) bool { return c.CustomerID == customer.ID }) {
		t.Errorf("got %+v, want customer %s in it", all, customer.ID)
	}
}
