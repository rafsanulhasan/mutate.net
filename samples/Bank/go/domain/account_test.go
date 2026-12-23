package domain_test

import (
	"errors"
	"testing"
	"time"

	"github.com/google/uuid"

	"example.com/bank/domain"
)

func newAccount(overdraft domain.Amount) *domain.Account {
	return domain.NewAccount(uuid.New(), uuid.New(), "CUR", "EUR", domain.NewDate(2026, 1, 1), overdraft)
}

func must(t *testing.T, err error) {
	t.Helper()
	if err != nil {
		t.Fatal(err)
	}
}

func wantErr(t *testing.T, err, want error) {
	t.Helper()
	if !errors.Is(err, want) {
		t.Errorf("got error %v, want %v", err, want)
	}
}

func wantNotOpen(t *testing.T, err error) {
	t.Helper()
	var notOpen *domain.AccountNotOpenError
	if !errors.As(err, &notOpen) {
		t.Errorf("got error %v, want an account that is not open", err)
	}
}

func TestCreditAndDebit(t *testing.T) {
	account := newAccount(100_00)
	must(t, account.Credit(50_00))
	must(t, account.Debit(120_00))
	if account.Balance() != -70_00 || account.Available() != 30_00 {
		t.Errorf("got a balance of %s and %s available, want -70.00 and 30.00", account.Balance(), account.Available())
	}

	var insufficient *domain.InsufficientFundsError
	if err := account.Debit(30_01); !errors.As(err, &insufficient) || insufficient.Available != 30_00 {
		t.Errorf("got error %v, want insufficient funds with 30.00 available", err)
	}
}

func TestAmountsMustBePositive(t *testing.T) {
	for _, amount := range []domain.Amount{0, -1_00} {
		t.Run(amount.String(), func(t *testing.T) {
			account := newAccount(0)
			wantErr(t, account.Credit(amount), domain.ErrCreditNotPositive)
			wantErr(t, account.Debit(amount), domain.ErrDebitNotPositive)
		})
	}
}

func TestFrozenAndClosedAccounts(t *testing.T) {
	account := newAccount(0)
	must(t, account.Freeze())
	wantNotOpen(t, account.Credit(1_00))
	account.Unfreeze()
	must(t, account.Credit(1_00))
	wantErr(t, account.Close(), domain.ErrBalanceNotZero)
	must(t, account.Debit(1_00))
	must(t, account.Close())
	if account.Status() != domain.StatusClosed {
		t.Errorf("got %s, want Closed", account.Status())
	}

	wantNotOpen(t, account.Freeze())
}

func TestOverdraftChanges(t *testing.T) {
	account := newAccount(100_00)
	must(t, account.Debit(80_00))
	wantErr(t, account.ChangeOverdraft(50_00), domain.ErrBelowOverdraft)
	wantErr(t, account.ChangeOverdraft(-1_00), domain.ErrNegativeOverdraft)
	must(t, account.ChangeOverdraft(80_00))
	if account.Available() != 0 {
		t.Errorf("got %s available, want 0.00", account.Available())
	}
}

func TestLedgerEntriesKnowTheirSign(t *testing.T) {
	credit := domain.LedgerEntry{
		ID:          uuid.New(),
		AccountID:   uuid.New(),
		Amount:      5_00,
		Currency:    "EUR",
		Kind:        domain.KindInterest,
		BookedAt:    time.Unix(0, 0),
		Description: "i",
	}
	debit := credit
	debit.Kind = domain.KindFee
	if credit.SignedAmount() != 5_00 || debit.SignedAmount() != -5_00 {
		t.Errorf("got %s and %s, want 5.00 and -5.00", credit.SignedAmount(), debit.SignedAmount())
	}
}
