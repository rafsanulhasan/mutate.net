// Package transfers moves money between accounts.
package transfers

import (
	"cmp"
	"fmt"
	"slices"
	"strings"
	"unicode/utf8"

	"github.com/google/uuid"

	"example.com/bank/application"
	"example.com/bank/domain"
)

// The fees and limits of a transfer.
const (
	InstantFee        domain.Amount = 50
	ForeignFeeRate    domain.Rate   = 2_500 // 0.25 %
	MinimumForeignFee domain.Amount = 2_00
	LargeTransfer     domain.Amount = 15_000_00
)

const maxReferenceLength = 140

// Request asks to move an amount, in the currency of the account it leaves.
type Request struct {
	From      uuid.UUID
	To        uuid.UUID
	Amount    domain.Amount
	Reference string
	Instant   bool
}

// Receipt is what a transfer booked.
type Receipt struct {
	ID       uuid.UUID
	Debited  domain.Amount
	Credited domain.Amount
	Fee      domain.Amount
	Rate     domain.Rate
}

// Outcome is the result of one transfer of a batch: a receipt or an error.
type Outcome struct {
	Receipt Receipt
	Err     error
}

// Service moves money between accounts, across currencies, with fees and limits.
type Service struct {
	accounts  application.AccountRepository
	customers application.CustomerRepository
	ledger    application.Ledger
	rates     application.ExchangeRates
	clock     application.Clock
}

// NewService makes the service.
func NewService(accounts application.AccountRepository, customers application.CustomerRepository, ledger application.Ledger, rates application.ExchangeRates, clock application.Clock) *Service {
	return &Service{accounts, customers, ledger, rates, clock}
}

// Transfer moves an amount from one account to another.
func (s *Service) Transfer(request Request) (Receipt, error) {
	if request.Amount <= 0 {
		return Receipt{}, domain.NewError("amount.positive", "The amount must be positive.")
	}

	if request.From == request.To {
		return Receipt{}, domain.NewError("transfer.sameAccount", "Pick two different accounts.")
	}

	if strings.TrimSpace(request.Reference) == "" || utf8.RuneCountInString(request.Reference) > maxReferenceLength {
		return Receipt{}, domain.NewError("reference.invalid", "A reference of 1 to 140 characters is required.")
	}

	from, fromFound := s.accounts.Get(request.From)
	to, toFound := s.accounts.Get(request.To)
	if !fromFound || !toFound {
		return Receipt{}, domain.NotFound("account")
	}

	if from.Status() != domain.StatusOpen || to.Status() != domain.StatusOpen {
		return Receipt{}, domain.NewError("account.notOpen", "Both accounts must be open.")
	}

	owner, ok := s.customers.Get(from.CustomerID)
	if !ok {
		return Receipt{}, domain.NotFound("customer")
	}

	if request.Amount >= LargeTransfer && owner.Risk >= domain.RiskHigh {
		return Receipt{}, domain.NewError("transfer.review", "Large transfers of high-risk customers need a review.")
	}

	var rate domain.Rate = domain.RateScale
	var fee domain.Amount
	if request.Instant {
		fee = InstantFee
	}

	if from.Currency != to.Currency {
		rate, ok = s.rates.Rate(from.Currency, to.Currency)
		if !ok {
			return Receipt{}, domain.NewError("fx.unavailable", fmt.Sprintf("No rate for %s/%s.", from.Currency, to.Currency))
		}

		foreignFee := domain.DivRound(int64(request.Amount)*int64(ForeignFeeRate), domain.RateScale)
		fee += max(MinimumForeignFee, domain.Amount(foreignFee))
	}

	debit := request.Amount + fee
	if debit > from.Available() {
		return Receipt{}, domain.NewError("funds.insufficient", fmt.Sprintf("Only %s is available.", from.Available()))
	}

	credit := domain.RoundToCurrency(int64(request.Amount)*int64(rate), domain.RateScale, to.Currency)
	if credit <= 0 {
		return Receipt{}, domain.NewError("amount.tooSmall", fmt.Sprintf("The amount is nothing in %s.", to.Currency))
	}

	if err := from.Debit(debit); err != nil {
		return Receipt{}, err
	}

	if err := to.Credit(credit); err != nil {
		return Receipt{}, err
	}

	s.post(from, request.Amount, domain.KindTransferOut, request.Reference)
	if fee > 0 {
		s.post(from, fee, domain.KindFee, "Transfer fee")
	}

	s.post(to, credit, domain.KindTransferIn, request.Reference)
	return Receipt{uuid.New(), debit, credit, fee, rate}, nil
}

// Batch runs the instant transfers first, then the smallest first.
func (s *Service) Batch(requests []Request) []Outcome {
	ordered := slices.Clone(requests)
	slices.SortStableFunc(ordered, func(a, b Request) int {
		if a.Instant != b.Instant {
			if a.Instant {
				return -1
			}

			return 1
		}

		return cmp.Compare(a.Amount, b.Amount)
	})

	outcomes := make([]Outcome, 0, len(ordered))
	for _, request := range ordered {
		receipt, err := s.Transfer(request)
		outcomes = append(outcomes, Outcome{receipt, err})
	}

	return outcomes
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
