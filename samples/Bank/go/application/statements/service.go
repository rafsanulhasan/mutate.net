// Package statements builds monthly statements from the ledger.
package statements

import (
	"fmt"
	"strings"
	"time"

	"github.com/google/uuid"

	"example.com/bank/application"
	"example.com/bank/domain"
)

// Line is one booking on a statement, with the balance after it.
type Line struct {
	Date        domain.Date
	Description string
	Amount      domain.Amount
	Balance     domain.Amount
}

// Statement is one month of an account.
type Statement struct {
	AccountID uuid.UUID
	Year      int
	Month     int
	Opening   domain.Amount
	Closing   domain.Amount
	Credits   domain.Amount
	Debits    domain.Amount
	Lines     []Line
	ByKind    map[domain.EntryKind]domain.Amount
}

// Service builds monthly statements from the ledger.
type Service struct {
	accounts application.AccountRepository
	ledger   application.Ledger
}

// NewService makes the service.
func NewService(accounts application.AccountRepository, ledger application.Ledger) *Service {
	return &Service{accounts, ledger}
}

// Build makes the statement of an account for a month, 1 to 12.
func (s *Service) Build(accountID uuid.UUID, year, month int) (Statement, error) {
	if month < 1 || month > 12 {
		return Statement{}, domain.NewError("month.invalid", "The month must be 1 to 12.")
	}

	if _, ok := s.accounts.Get(accountID); !ok {
		return Statement{}, domain.NotFound("account")
	}

	first := domain.NewDate(year, time.Month(month), 1)
	next := first.AddMonths(1)
	statement := Statement{AccountID: accountID, Year: year, Month: month, ByKind: map[domain.EntryKind]domain.Amount{}}
	var inMonth []domain.LedgerEntry
	for _, entry := range s.ledger.ForAccount(accountID) {
		day := domain.DateOf(entry.BookedAt)
		if day < first {
			statement.Opening += entry.SignedAmount()
		}

		if day >= first && day < next {
			inMonth = append(inMonth, entry)
		}
	}

	statement.Closing = statement.Opening
	for _, entry := range inMonth {
		statement.Closing += entry.SignedAmount()
		statement.Lines = append(statement.Lines, Line{domain.DateOf(entry.BookedAt), entry.Description, entry.SignedAmount(), statement.Closing})
		if entry.IsCredit() {
			statement.Credits += entry.Amount
		} else {
			statement.Debits += entry.Amount
		}

		statement.ByKind[entry.Kind] += entry.Amount
	}

	return statement, nil
}

// Render writes a statement as text.
func Render(statement Statement) string {
	var text strings.Builder
	fmt.Fprintf(&text, "Statement %d-%02d\n", statement.Year, statement.Month)
	fmt.Fprintf(&text, "Opening balance %s\n", statement.Opening.Grouped())
	for _, line := range statement.Lines {
		fmt.Fprintf(&text, "%s %-30s %12s %12s\n", line.Date, line.Description, line.Amount.Grouped(), line.Balance.Grouped())
	}

	fmt.Fprintf(&text, "Closing balance %s\n", statement.Closing.Grouped())
	return text.String()
}
