package bank_test

import (
	"errors"
	"fmt"
	"maps"
	"slices"
	"strings"
	"testing"
	"time"

	"github.com/google/uuid"

	"example.com/bank"
	"example.com/bank/application"
	"example.com/bank/application/customers"
	"example.com/bank/domain"
	"example.com/bank/internal/banktest"
)

// Every product from the first request to month end, through validator, policy, calculator, service, mapper, ledger
// and notifications together. The unit tests check each part on its own and leave mutants alive that only show when
// the parts meet: a message nobody reads, a limit that is off by one, a fee that never reaches the ledger.

func termOf(code string) int {
	switch code {
	case "TER11", "PER12", "CAR7", "CRE10":
		return 36
	case "MOR8":
		return 66
	default:
		return 0
	}
}

func openContract(t *testing.T, desk product, customer domain.Customer, amount domain.Amount) application.ProductContract {
	t.Helper()
	contract, err := desk.Open(application.ProductRequest{CustomerID: customer.ID, Amount: amount, TermMonths: termOf(desk.Product()), Currency: "EUR"})
	if err != nil {
		t.Fatalf("opening %s: %v", desk.Product(), err)
	}

	return contract
}

// wantRefusal checks every error of a refused request, as "code: message".
func wantRefusal(t *testing.T, err error, want ...string) {
	t.Helper()
	var list domain.Errors
	var single domain.Error
	if !errors.As(err, &list) && errors.As(err, &single) {
		list = domain.Errors{single}
	}

	var got []string
	for _, e := range list {
		got = append(got, e.Code+": "+e.Message)
	}

	if !slices.Equal(got, want) {
		t.Errorf("got %q (%v), want %q", got, err, want)
	}
}

func income(amount domain.Amount) func(*customers.RegisterCustomer) {
	return func(r *customers.RegisterCustomer) { r.MonthlyIncome = amount }
}

func segment(segment domain.Segment) func(*customers.RegisterCustomer) {
	return func(r *customers.RegisterCustomer) { r.Segment = segment }
}

func country(code string) func(*customers.RegisterCustomer) {
	return func(r *customers.RegisterCustomer) { r.Country = code }
}

// statement lists the bookings on the account of a contract, sorted by text.
func statement(fixture *banktest.Fixture, contract application.ProductContract) []string {
	var lines []string
	for _, entry := range fixture.Ledger.ForAccount(contract.AccountID) {
		lines = append(lines, fmt.Sprintf("%s %s", entry.Description, entry.SignedAmount()))
	}

	slices.Sort(lines)
	return lines
}

func TestARequestOverTheLimitsIsToldEveryReason(t *testing.T) {
	tests := []struct {
		code             string
		maxAmount        domain.Amount
		minTerm, maxTerm int
	}{
		{"SAV7", 1_000_000_00, 0, 0},
		{"CHE8", 250_000_00, 0, 0},
		{"TER11", 2_000_000_00, 3, 120},
		{"REW7", 100_000_00, 0, 0},
		{"MOR8", 1_500_000_00, 60, 360},
		{"PER12", 75_000_00, 6, 96},
		{"CAR7", 120_000_00, 12, 84},
		{"CRE10", 25_000_00, 1, 36},
		{"PAY8", 500_000_00, 0, 0},
		{"FRA5", 10_000_000_00, 0, 0},
		{"FOR15", 1_000_000_00, 0, 0},
		{"COM10", 10_000_000_00, 0, 0},
	}
	for _, tt := range tests {
		t.Run(tt.code, func(t *testing.T) {
			desk := productFor(t, tt.code, banktest.NewEmpty(t))
			termRange := fmt.Sprintf("term.range: The term must be %d to %d months.", tt.minTerm, tt.maxTerm)
			_, err := desk.Open(application.ProductRequest{Amount: tt.maxAmount + 1, TermMonths: tt.maxTerm + 1, Currency: "XYZ", Purpose: strings.Repeat("x", 201)})
			wantRefusal(t, err,
				"customer.required: A customer is required.",
				fmt.Sprintf("amount.max: The amount may not exceed %d.", tt.maxAmount/100),
				termRange,
				"currency.unsupported: The currency is not supported.",
				"purpose.length: The purpose is too long.")

			_, err = desk.Open(application.ProductRequest{CustomerID: uuid.New(), Amount: 0, TermMonths: tt.minTerm - 1, Currency: "EUR"})
			wantRefusal(t, err, "amount.positive: The amount must be positive.", termRange)

			// The limits themselves are allowed; what is wrong here is only the customer.
			for _, term := range []int{tt.minTerm, tt.maxTerm} {
				_, err = desk.Open(application.ProductRequest{CustomerID: uuid.New(), Amount: tt.maxAmount, TermMonths: term, Currency: "EUR", Purpose: strings.Repeat("x", 200)})
				wantRefusal(t, err, "customer.notFound: customer was not found.")
			}
		})
	}
}

func TestCustomersTheProductIsNotForAreToldWhy(t *testing.T) {
	for _, code := range bank.ProductCodes {
		t.Run(code, func(t *testing.T) {
			fixture := banktest.NewEmpty(t)
			desk := productFor(t, code, fixture)
			abroad := fixture.NewCustomer(t, country("PT"))
			request := application.ProductRequest{CustomerID: abroad.ID, Amount: 1_000_00, TermMonths: termOf(code), Currency: "EUR"}
			_, err := desk.Open(request)
			wantRefusal(t, err, "customer.notEligible: The customer may not hold this product.")

			highRisk := fixture.NewCustomer(t, segment(domain.SegmentBusiness), income(60_000_00))
			if highRisk.Risk != domain.RiskHigh {
				t.Errorf("got %s risk, want High", highRisk.Risk)
			}

			request.CustomerID = highRisk.ID
			_, err = desk.Open(request)
			wantRefusal(t, err, "review.required: The request needs a manual review.")
			if got := desk.Portfolio(); got != 0 {
				t.Errorf("got a portfolio of %s, want 0.00", got)
			}
		})
	}
}

func TestAContractIsShownAndAnnounced(t *testing.T) {
	tests := []struct{ code, want string }{
		{"SAV7", "10,000.00 | 2.03 % | silver | open-ended | active"},
		{"CHE8", "10,000.00 | 0.28 % | silver | open-ended | active"},
		{"TER11", "10,000.00 | 3.13 % | silver | 3 years | active"},
		{"REW7", "10,000.00 | 0.98 % | silver | open-ended | active"},
		{"MOR8", "10,000.00 | 3.40 % | silver | 5 years 6 months | active"},
		{"PER12", "10,000.00 | 6.40 % | silver | 3 years | active"},
		{"CAR7", "10,000.00 | 5.00 % | silver | 3 years | active"},
		{"CRE10", "10,000.00 | 14.90 % | silver | 3 years | active"},
	}
	for _, tt := range tests {
		t.Run(tt.code, func(t *testing.T) {
			fixture := banktest.NewEmpty(t)
			desk := productFor(t, tt.code, fixture)
			contract := openContract(t, desk, fixture.NewCustomer(t, income(9_000_00)), 10_000_00)
			want := fmt.Sprintf("%s-%s | %s", tt.code, strings.ToUpper(contract.ID.String()[:8]), tt.want)
			if got := desk.show(contract.StartsOn, contract); !slices.Equal(got, []string{want}) {
				t.Errorf("got %q, want %q", got, want)
			}

			sent := fixture.Notifications.Sent()
			if len(sent) != 1 {
				t.Fatalf("got %d notifications, want 1", len(sent))
			}

			values := map[string]string{"amount": "10000.00", "rate": strings.Split(tt.want, " | ")[1], "tier": "Silver"}
			if !maps.Equal(sent[0].Values, values) {
				t.Errorf("got %v, want %v", sent[0].Values, values)
			}
		})
	}
}

func TestThePortfolioAddsUpContractsAndTiers(t *testing.T) {
	for _, code := range bank.ProductCodes {
		t.Run(code, func(t *testing.T) {
			fixture := banktest.NewEmpty(t)
			desk := productFor(t, code, fixture)
			retail := fixture.NewCustomer(t, income(9_000_00))
			premier := fixture.NewCustomer(t, segment(domain.SegmentPremier), income(9_000_00))
			small := openContract(t, desk, retail, 600_00)
			other := openContract(t, desk, retail, 700_00)
			silver := openContract(t, desk, premier, 800_00)
			if got := desk.Portfolio(); got != 2_100_00 {
				t.Errorf("got a portfolio of %s, want 2100.00", got)
			}

			if got, want := desk.TierMix(), map[domain.ProductTier]int{domain.TierBronze: 2, domain.TierSilver: 1}; !maps.Equal(got, want) {
				t.Errorf("got tiers %v, want %v", got, want)
			}

			var amounts []string
			for _, line := range desk.show(small.StartsOn, small, silver, other) {
				amounts = append(amounts, strings.Split(line, " | ")[1])
			}

			if want := []string{"800.00", "700.00", "600.00"}; !slices.Equal(amounts, want) {
				t.Errorf("got %q, want %q", amounts, want)
			}

			if got := desk.show(small.StartsOn-1, small)[0]; !strings.HasSuffix(got, "pending") {
				t.Errorf("got %q the day before, want it pending", got)
			}
		})
	}
}

func TestMonthEndPassesOverFrozenAccounts(t *testing.T) {
	for _, code := range bank.ProductCodes {
		t.Run(code, func(t *testing.T) {
			fixture := banktest.NewEmpty(t)
			desk := productFor(t, code, fixture)
			customer := fixture.NewCustomer(t, income(9_000_00))
			frozen := openContract(t, desk, customer, 1_000_00)
			open := openContract(t, desk, customer, 1_000_00)

			// Month end goes by start date: the frozen account has to come first to show that the next one still has its turn.
			frozen.StartsOn--
			fixture.Contracts[code].Add(frozen)
			frozenAccount, _ := fixture.AccountRepository.Get(frozen.AccountID)
			if err := frozenAccount.Freeze(); err != nil {
				t.Fatal(err)
			}

			before := len(statement(fixture, frozen))
			result, err := desk.ApplyMonthEnd(domain.NewDate(2026, time.June, 30))
			if err != nil {
				t.Fatal(err)
			}

			if result.Product != code || result.Contracts != 1 {
				t.Errorf("got %d contracts of %s, want 1 of %s", result.Contracts, result.Product, code)
			}

			if got := len(statement(fixture, frozen)); got != before {
				t.Errorf("got %d bookings on the frozen account, want %d", got, before)
			}

			var booked domain.Amount
			for _, entry := range fixture.Ledger.ForAccount(open.AccountID) {
				booked += entry.SignedAmount()
			}

			openAccount, _ := fixture.AccountRepository.Get(open.AccountID)
			if openAccount.Balance() != booked {
				t.Errorf("got a balance of %s, want the %s of the ledger", openAccount.Balance(), booked)
			}
		})
	}
}

func TestTheLedgerTellsTheWholeStory(t *testing.T) {
	tests := []struct{ code, bookings, totals string }{
		{"SAV7", "Cash -400.00, Monthly fee -4.00, Monthly fee -4.00, Monthly interest 0.75, Monthly interest 0.87, Opening deposit 1000.00", "0.75/4.00, 0.87/4.00"},
		{"CHE8", "Cash -400.00, Monthly interest 0.05, Monthly interest 0.18, Opening deposit 1000.00", "0.05/0.00, 0.18/0.00"},
		{"TER11", "Cash -400.00, Monthly fee -5.00, Monthly fee -5.00, Monthly interest 1.25, Monthly interest 1.37, Opening deposit 1000.00", "1.25/5.00, 1.37/5.00"},
		{"REW7", "Cash -400.00, Monthly interest 0.25, Monthly interest 0.38, Opening deposit 1000.00", "0.25/0.00, 0.38/0.00"},
		{"MOR8", "Instalment received 16.86, Instalment received 16.86, Loan disbursement -1000.00, Loan interest -3.21, Loan interest -3.25", "16.86/3.25, 16.86/3.21"},
		{"PER12", "Instalment received 30.83, Instalment received 30.83, Loan disbursement -1000.00, Loan interest -5.61, Loan interest -5.75", "30.83/5.75, 30.83/5.61"},
		{"CAR7", "Instalment received 30.20, Instalment received 30.20, Loan disbursement -1000.00, Loan interest -4.47, Loan interest -4.58", "30.20/4.58, 30.20/4.47"},
		{"CRE10", "Instalment received 34.86, Instalment received 34.86, Loan disbursement -1000.00, Loan interest -12.55, Loan interest -12.83", "34.86/12.83, 34.86/12.55"},
		{"PAY8", "Cash -400.00, Funding 1000.00, Monthly service charge -0.60, Monthly service charge -0.60, Set-up charge -1.50", "0.00/0.60, 0.00/0.60"},
		{"FRA5", "Cash -400.00, Funding 1000.00", "0.00/0.00, 0.00/0.00"},
		{"FOR15", "Cash -400.00, Funding 1000.00, Monthly service charge -1.60, Monthly service charge -1.60, Set-up charge -4.00", "0.00/1.60, 0.00/1.60"},
		{"COM10", "Cash -400.00, Funding 1000.00, Monthly service charge -0.40, Monthly service charge -0.40, Set-up charge -1.00", "0.00/0.40, 0.00/0.40"},
	}
	for _, tt := range tests {
		t.Run(tt.code, func(t *testing.T) {
			fixture := banktest.NewEmpty(t)
			desk := productFor(t, tt.code, fixture)
			contract := openContract(t, desk, fixture.NewCustomer(t, income(9_000_00)), 1_000_00)

			// A loan account has nothing to withdraw, so this is refused there.
			_, _ = fixture.Accounts.Withdraw(contract.AccountID, 400_00, "Cash")

			var totals []string
			for _, monthEnd := range []domain.Date{domain.NewDate(2026, time.June, 30), domain.NewDate(2028, time.July, 31)} {
				result, err := desk.ApplyMonthEnd(monthEnd)
				if err != nil {
					t.Fatal(err)
				}

				totals = append(totals, fmt.Sprintf("%s/%s", result.Credited, result.Charged))
			}

			if got := strings.Join(statement(fixture, contract), ", "); got != tt.bookings {
				t.Errorf("got bookings\n%s\nwant\n%s", got, tt.bookings)
			}

			if got := strings.Join(totals, ", "); got != tt.totals {
				t.Errorf("got totals %s, want %s", got, tt.totals)
			}
		})
	}
}
