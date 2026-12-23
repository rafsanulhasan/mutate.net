package accounts_test

import (
	"testing"

	"github.com/google/uuid"

	"example.com/bank/application/customers"
	"example.com/bank/domain"
	"example.com/bank/internal/banktest"
)

// open makes a bank with one more account.
func open(t *testing.T, deposit, overdraft domain.Amount) (*banktest.Fixture, *domain.Account) {
	t.Helper()
	fixture := banktest.New(t)
	return fixture, fixture.NewAccount(t, fixture.NewCustomer(t).ID, "EUR", deposit, overdraft)
}

func must(t *testing.T, err error) {
	t.Helper()
	if err != nil {
		t.Fatal(err)
	}
}

func TestOpenRefusesUnknownCustomersAndCurrencies(t *testing.T) {
	fixture := banktest.New(t)
	customer := fixture.NewCustomer(t)
	_, err := fixture.Accounts.Open(uuid.New(), "CUR", "EUR", 0)
	banktest.WantCode(t, err, "customer.notFound")
	_, err = fixture.Accounts.Open(customer.ID, "CUR", "XYZ", 0)
	banktest.WantCode(t, err, "currency.unsupported")
}

func TestHighRiskCustomersGetNoOverdraft(t *testing.T) {
	fixture := banktest.New(t)
	customer := fixture.NewCustomer(t, func(r *customers.RegisterCustomer) {
		r.Country = "PT"
		r.Segment = domain.SegmentBusiness
		r.MonthlyIncome = 0
	})
	if customer.Risk != domain.RiskHigh {
		t.Errorf("got %s risk, want High", customer.Risk)
	}

	_, err := fixture.Accounts.Open(customer.ID, "CUR", "EUR", 500_00)
	banktest.WantCode(t, err, "overdraft.notAllowed")
}

func TestACustomerHoldsAtMostTenOpenAccounts(t *testing.T) {
	fixture := banktest.New(t)
	customer := fixture.NewCustomer(t)
	for range 10 {
		_, err := fixture.Accounts.Open(customer.ID, "CUR", "EUR", 0)
		must(t, err)
	}

	_, err := fixture.Accounts.Open(customer.ID, "CUR", "EUR", 0)
	banktest.WantCode(t, err, "account.tooMany")
}

func TestDepositAndWithdrawMoveTheBalance(t *testing.T) {
	fixture, account := open(t, 1_000_00, 0)
	after, err := fixture.Accounts.Withdraw(account.ID, 250_00, "rent")
	must(t, err)
	if after != 750_00 || account.Balance() != 750_00 {
		t.Errorf("got %s and a balance of %s, want 750.00", after, account.Balance())
	}
}

func TestAmountsMustBePositive(t *testing.T) {
	for _, amount := range []domain.Amount{0, -5_00} {
		t.Run(amount.String(), func(t *testing.T) {
			fixture, account := open(t, 0, 0)
			_, err := fixture.Accounts.Deposit(account.ID, amount, "x")
			banktest.WantCode(t, err, "amount.positive")
			_, err = fixture.Accounts.Withdraw(account.ID, amount, "x")
			banktest.WantCode(t, err, "amount.positive")
		})
	}
}

func TestWithdrawalsRespectTheDailyLimit(t *testing.T) {
	fixture, account := open(t, 9_000_00, 0)
	_, err := fixture.Accounts.Withdraw(account.ID, 3_000_00, "a")
	must(t, err)
	_, err = fixture.Accounts.Withdraw(account.ID, 2_000_00, "b")
	must(t, err)
	_, err = fixture.Accounts.Withdraw(account.ID, 1, "c")
	banktest.WantCode(t, err, "limit.daily")
}

func TestWithdrawalsCannotExceedBalanceAndOverdraft(t *testing.T) {
	fixture, account := open(t, 100_00, 50_00)
	_, err := fixture.Accounts.Withdraw(account.ID, 150_01, "x")
	banktest.WantCode(t, err, "funds.insufficient")
	after, err := fixture.Accounts.Withdraw(account.ID, 150_00, "x")
	must(t, err)
	if after != -50_00 {
		t.Errorf("got %s, want -50.00", after)
	}
}

func TestFrozenAccountsTakeNoBookings(t *testing.T) {
	fixture, account := open(t, 100_00, 0)
	must(t, account.Freeze())
	_, err := fixture.Accounts.Deposit(account.ID, 1_00, "x")
	banktest.WantCode(t, err, "account.notOpen")
	_, err = fixture.Accounts.Withdraw(account.ID, 1_00, "x")
	banktest.WantCode(t, err, "account.notOpen")
	account.Unfreeze()
	_, err = fixture.Accounts.Deposit(account.ID, 1_00, "x")
	must(t, err)
}

func TestOnlyEmptyAccountsClose(t *testing.T) {
	fixture, account := open(t, 10_00, 0)
	banktest.WantCode(t, fixture.Accounts.Close(account.ID), "account.notEmpty")
	_, err := fixture.Accounts.Withdraw(account.ID, 10_00, "x")
	must(t, err)
	must(t, fixture.Accounts.Close(account.ID))
	if account.Status() != domain.StatusClosed {
		t.Errorf("got %s, want Closed", account.Status())
	}

	banktest.WantCode(t, fixture.Accounts.Close(uuid.New()), "account.notFound")
}

func TestSummariesListOpenAccountsByProductThenBalance(t *testing.T) {
	fixture := banktest.New(t)
	customer := fixture.NewCustomer(t)
	a, err := fixture.Accounts.Open(customer.ID, "SAV", "EUR", 0)
	must(t, err)
	b, err := fixture.Accounts.Open(customer.ID, "CUR", "EUR", 0)
	must(t, err)
	c, err := fixture.Accounts.Open(customer.ID, "CUR", "EUR", 0)
	must(t, err)
	_, err = fixture.Accounts.Deposit(c.ID, 50_00, "x")
	must(t, err)
	must(t, fixture.Accounts.Close(a.ID))

	summaries := fixture.Accounts.Summaries(customer.ID)
	if len(summaries) != 2 || summaries[0].ID != c.ID || summaries[1].ID != b.ID {
		t.Errorf("got %+v, want %s and %s", summaries, c.ID, b.ID)
	}
}
