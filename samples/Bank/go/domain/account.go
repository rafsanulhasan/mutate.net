package domain

import (
	"errors"
	"fmt"
	"time"

	"github.com/google/uuid"
)

// AccountStatus tells whether an account takes bookings.
type AccountStatus int

// The statuses of an account.
const (
	StatusOpen AccountStatus = iota
	StatusFrozen
	StatusClosed
)

func (s AccountStatus) String() string {
	return [...]string{"Open", "Frozen", "Closed"}[s]
}

// EntryKind is the reason of a booking.
type EntryKind int

// The kinds of bookings.
const (
	KindDeposit EntryKind = iota
	KindWithdrawal
	KindTransferIn
	KindTransferOut
	KindInterest
	KindFee
	KindPayment
)

func (k EntryKind) String() string {
	return [...]string{"Deposit", "Withdrawal", "TransferIn", "TransferOut", "Interest", "Fee", "Payment"}[k]
}

// LedgerEntry is one booking on an account.
type LedgerEntry struct {
	ID          uuid.UUID
	AccountID   uuid.UUID
	Amount      Amount
	Currency    string
	Kind        EntryKind
	BookedAt    time.Time
	Description string
}

// IsCredit reports whether the booking adds to the balance.
func (e LedgerEntry) IsCredit() bool {
	return e.Kind == KindDeposit || e.Kind == KindTransferIn || e.Kind == KindInterest
}

// SignedAmount is the change of the balance.
func (e LedgerEntry) SignedAmount() Amount {
	if e.IsCredit() {
		return e.Amount
	}

	return -e.Amount
}

// The rules of an account.
var (
	ErrCreditNotPositive = errors.New("a credit must be positive")
	ErrDebitNotPositive  = errors.New("a debit must be positive")
	ErrBalanceNotZero    = errors.New("the account still holds a balance")
	ErrNegativeOverdraft = errors.New("an overdraft limit cannot be negative")
	ErrBelowOverdraft    = errors.New("the balance is below the new limit")
)

// InsufficientFundsError is returned when an account cannot cover a debit.
type InsufficientFundsError struct {
	AccountID uuid.UUID
	Requested Amount
	Available Amount
}

func (e *InsufficientFundsError) Error() string {
	return fmt.Sprintf("account %s has %s available, %s requested", e.AccountID, e.Available, e.Requested)
}

// AccountNotOpenError is returned when an operation needs an account that is not open.
type AccountNotOpenError struct {
	AccountID uuid.UUID
	Status    AccountStatus
}

func (e *AccountNotOpenError) Error() string {
	return fmt.Sprintf("account %s is %s", e.AccountID, e.Status)
}

// Account is an account, with its balance and status.
type Account struct {
	ID         uuid.UUID
	CustomerID uuid.UUID
	Product    string
	Currency   string
	OpenedOn   Date

	overdraftLimit Amount
	balance        Amount
	status         AccountStatus
}

// NewAccount opens an empty account.
func NewAccount(id, customerID uuid.UUID, product, currency string, openedOn Date, overdraftLimit Amount) *Account {
	return &Account{
		ID:             id,
		CustomerID:     customerID,
		Product:        product,
		Currency:       currency,
		OpenedOn:       openedOn,
		overdraftLimit: overdraftLimit,
	}
}

// OverdraftLimit is how far the balance may go below zero.
func (a *Account) OverdraftLimit() Amount { return a.overdraftLimit }

// Balance is what the account holds.
func (a *Account) Balance() Amount { return a.balance }

// Status tells whether the account takes bookings.
func (a *Account) Status() AccountStatus { return a.status }

// Available is what can be debited.
func (a *Account) Available() Amount { return a.balance + a.overdraftLimit }

// Credit adds to the balance.
func (a *Account) Credit(amount Amount) error {
	if err := a.ensureOpen(); err != nil {
		return err
	}

	if amount <= 0 {
		return ErrCreditNotPositive
	}

	a.balance += amount
	return nil
}

// Debit takes off the balance, down to the overdraft limit.
func (a *Account) Debit(amount Amount) error {
	if err := a.ensureOpen(); err != nil {
		return err
	}

	if amount <= 0 {
		return ErrDebitNotPositive
	}

	if amount > a.Available() {
		return &InsufficientFundsError{a.ID, amount, a.Available()}
	}

	a.balance -= amount
	return nil
}

// Freeze stops bookings.
func (a *Account) Freeze() error {
	if a.status == StatusClosed {
		return &AccountNotOpenError{a.ID, a.status}
	}

	a.status = StatusFrozen
	return nil
}

// Unfreeze allows bookings again.
func (a *Account) Unfreeze() {
	if a.status == StatusFrozen {
		a.status = StatusOpen
	}
}

// Close closes an empty account.
func (a *Account) Close() error {
	if a.balance != 0 {
		return fmt.Errorf("closing account %s with %s: %w", a.ID, a.balance, ErrBalanceNotZero)
	}

	a.status = StatusClosed
	return nil
}

// ChangeOverdraft sets another overdraft limit.
func (a *Account) ChangeOverdraft(limit Amount) error {
	if limit < 0 {
		return ErrNegativeOverdraft
	}

	if a.balance < -limit {
		return ErrBelowOverdraft
	}

	a.overdraftLimit = limit
	return nil
}

func (a *Account) ensureOpen() error {
	if a.status != StatusOpen {
		return &AccountNotOpenError{a.ID, a.status}
	}

	return nil
}
