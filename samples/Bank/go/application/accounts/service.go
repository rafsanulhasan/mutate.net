// Package accounts opens accounts and books deposits and withdrawals.
package accounts

import (
	"cmp"
	"fmt"
	"slices"

	"github.com/google/uuid"

	"example.com/bank/application"
	"example.com/bank/domain"
)

// DailyWithdrawalLimit is the most a customer takes off an account in a day.
const DailyWithdrawalLimit domain.Amount = 5_000_00

const maxOpenAccounts = 10

// Summary is an account as its holder sees it.
type Summary struct {
	ID        uuid.UUID
	Product   string
	Currency  string
	Balance   domain.Amount
	Available domain.Amount
	Status    domain.AccountStatus
}

// Service opens accounts and books deposits and withdrawals.
type Service struct {
	customers application.CustomerRepository
	accounts  application.AccountRepository
	ledger    application.Ledger
	clock     application.Clock
}

// NewService makes the service.
func NewService(customers application.CustomerRepository, accounts application.AccountRepository, ledger application.Ledger, clock application.Clock) *Service {
	return &Service{customers, accounts, ledger, clock}
}

// Open opens an account for a customer.
func (s *Service) Open(customerID uuid.UUID, product, currency string, overdraft domain.Amount) (*domain.Account, error) {
	customer, ok := s.customers.Get(customerID)
	if !ok {
		return nil, domain.NotFound("customer")
	}

	if !domain.IsSupportedCurrency(currency) {
		return nil, domain.NewError("currency.unsupported", currency+" is not supported.")
	}

	today := application.Today(s.clock)
	if overdraft > 0 && (customer.Risk >= domain.RiskHigh || !customer.IsAdultOn(today)) {
		return nil, domain.NewError("overdraft.notAllowed", "No overdraft for this customer.")
	}

	open := 0
	for _, account := range s.accounts.ByCustomer(customerID) {
		if account.Status() != domain.StatusClosed {
			open++
		}
	}

	if open >= maxOpenAccounts {
		return nil, domain.NewError("account.tooMany", fmt.Sprintf("A customer may hold at most %d open accounts.", maxOpenAccounts))
	}

	account := domain.NewAccount(uuid.New(), customerID, product, currency, today, overdraft)
	s.accounts.Add(account)
	return account, nil
}

// Deposit adds to an account and returns the new balance.
func (s *Service) Deposit(accountID uuid.UUID, amount domain.Amount, description string) (domain.Amount, error) {
	if amount <= 0 {
		return 0, domain.NewError("amount.positive", "The amount must be positive.")
	}

	account, ok := s.accounts.Get(accountID)
	if !ok {
		return 0, domain.NotFound("account")
	}

	if account.Status() != domain.StatusOpen {
		return 0, domain.NewError("account.notOpen", fmt.Sprintf("The account is %s.", account.Status()))
	}

	if err := account.Credit(amount); err != nil {
		return 0, err
	}

	s.post(account, amount, domain.KindDeposit, description)
	return account.Balance(), nil
}

// Withdraw takes off an account, within the daily limit, and returns the new balance.
func (s *Service) Withdraw(accountID uuid.UUID, amount domain.Amount, description string) (domain.Amount, error) {
	if amount <= 0 {
		return 0, domain.NewError("amount.positive", "The amount must be positive.")
	}

	account, ok := s.accounts.Get(accountID)
	if !ok {
		return 0, domain.NotFound("account")
	}

	if account.Status() != domain.StatusOpen {
		return 0, domain.NewError("account.notOpen", fmt.Sprintf("The account is %s.", account.Status()))
	}

	today := application.Today(s.clock)
	var withdrawn domain.Amount
	for _, entry := range s.ledger.ForAccount(accountID) {
		if entry.Kind == domain.KindWithdrawal && domain.DateOf(entry.BookedAt) == today {
			withdrawn += entry.Amount
		}
	}

	if withdrawn+amount > DailyWithdrawalLimit {
		return 0, domain.NewError("limit.daily", fmt.Sprintf("The daily limit of %s would be exceeded.", DailyWithdrawalLimit))
	}

	if amount > account.Available() {
		return 0, domain.NewError("funds.insufficient", fmt.Sprintf("Only %s is available.", account.Available()))
	}

	if err := account.Debit(amount); err != nil {
		return 0, err
	}

	s.post(account, amount, domain.KindWithdrawal, description)
	return account.Balance(), nil
}

// Summaries lists the accounts of a customer that are not closed, by product and then the highest balance first.
func (s *Service) Summaries(customerID uuid.UUID) []Summary {
	var summaries []Summary
	for _, account := range s.accounts.ByCustomer(customerID) {
		if account.Status() != domain.StatusClosed {
			summaries = append(summaries, Summary{account.ID, account.Product, account.Currency, account.Balance(), account.Available(), account.Status()})
		}
	}

	slices.SortStableFunc(summaries, func(a, b Summary) int {
		return cmp.Or(cmp.Compare(a.Product, b.Product), cmp.Compare(b.Balance, a.Balance))
	})
	return summaries
}

// Close closes an empty account.
func (s *Service) Close(accountID uuid.UUID) error {
	account, ok := s.accounts.Get(accountID)
	if !ok {
		return domain.NotFound("account")
	}

	if account.Balance() != 0 {
		return domain.NewError("account.notEmpty", "Empty the account before closing it.")
	}

	return account.Close()
}

func (s *Service) post(account *domain.Account, amount domain.Amount, kind domain.EntryKind, description string) {
	s.ledger.Post(domain.LedgerEntry{
		ID:          uuid.New(),
		AccountID:   account.ID,
		Amount:      amount,
		Currency:    account.Currency,
		Kind:        kind,
		BookedAt:    s.clock.Now(),
		Description: description,
	})
}
