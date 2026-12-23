package statements_test

import (
	"fmt"
	"strings"
	"testing"

	"github.com/google/uuid"

	"example.com/bank/application/statements"
	"example.com/bank/domain"
	"example.com/bank/internal/banktest"
)

func TestAStatementTotalsTheMonth(t *testing.T) {
	fixture := banktest.New(t)
	account := fixture.NewAccount(t, fixture.NewCustomer(t).ID, "EUR", 500_00, 0)
	if _, err := fixture.Accounts.Withdraw(account.ID, 120_00, "groceries"); err != nil {
		t.Fatal(err)
	}

	if _, err := fixture.Accounts.Deposit(account.ID, 20_00, "refund"); err != nil {
		t.Fatal(err)
	}

	fixture.Ledger.Post(domain.LedgerEntry{
		ID:          uuid.New(),
		AccountID:   account.ID,
		Amount:      100_00,
		Currency:    "EUR",
		Kind:        domain.KindDeposit,
		BookedAt:    banktest.Now.AddDate(0, -1, 0),
		Description: "earlier",
	})

	statement, err := fixture.Statements.Build(account.ID, 2026, 6)
	if err != nil {
		t.Fatal(err)
	}

	if statement.Opening != 100_00 || statement.Closing != 500_00 {
		t.Errorf("got %s to %s, want 100.00 to 500.00", statement.Opening, statement.Closing)
	}

	if statement.Credits != 520_00 || statement.Debits != 120_00 {
		t.Errorf("got %s in and %s out, want 520.00 and 120.00", statement.Credits, statement.Debits)
	}

	if len(statement.Lines) != 3 {
		t.Errorf("got %d lines, want 3", len(statement.Lines))
	}

	if got := statement.ByKind[domain.KindDeposit]; got != 520_00 {
		t.Errorf("got %s of deposits, want 520.00", got)
	}

	text := statements.Render(statement)
	for _, want := range []string{"Statement 2026-06", "Closing balance 500.00"} {
		if !strings.Contains(text, want) {
			t.Errorf("got %q, want it to hold %q", text, want)
		}
	}
}

func TestTheMonthMustExist(t *testing.T) {
	for _, month := range []int{0, 13} {
		t.Run(fmt.Sprint(month), func(t *testing.T) {
			_, err := banktest.New(t).Statements.Build(uuid.New(), 2026, month)
			banktest.WantCode(t, err, "month.invalid")
		})
	}
}

func TestUnknownAccountsHaveNoStatement(t *testing.T) {
	_, err := banktest.New(t).Statements.Build(uuid.New(), 2026, 6)
	banktest.WantCode(t, err, "account.notFound")
}
