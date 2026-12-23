// Package personalloan prices, opens and services the Personal Loan product, a loan that is paid off monthly.
package personalloan

import (
	"cmp"
	"fmt"
	"slices"

	"github.com/google/uuid"

	"example.com/bank/application"
	"example.com/bank/domain"
	"example.com/bank/domain/products"
)

// ProductCode is the code of the product.
const ProductCode = "PER12"

// Quote is an offer to a customer.
type Quote struct {
	CustomerID    uuid.UUID
	Amount        domain.Amount
	TermMonths    int
	Rate          domain.Rate
	MonthlyAmount domain.Amount
	Tier          domain.ProductTier
	ManualReview  bool
}

// Service quotes, opens and services Personal Loan contracts.
type Service struct {
	customers     application.CustomerRepository
	accounts      application.AccountRepository
	ledger        application.Ledger
	contracts     application.ContractRepository
	notifications application.NotificationSender
	clock         application.Clock
	policy        products.PersonalLoanPolicy
	calculator    Calculator
	validator     *Validator
}

// NewService makes the service over the repository of this product's contracts.
func NewService(
	customers application.CustomerRepository,
	accounts application.AccountRepository,
	ledger application.Ledger,
	contracts application.ContractRepository,
	notifications application.NotificationSender,
	clock application.Clock,
) *Service {
	return &Service{
		customers:     customers,
		accounts:      accounts,
		ledger:        ledger,
		contracts:     contracts,
		notifications: notifications,
		clock:         clock,
		validator:     NewValidator(),
	}
}

// Product is the code of the product.
func (s *Service) Product() string { return ProductCode }

// Quote works out an offer, without booking anything.
func (s *Service) Quote(request application.ProductRequest) (Quote, error) {
	if errs := s.validator.Validate(request); len(errs) > 0 {
		return Quote{}, errs
	}

	customer, ok := s.customers.Get(request.CustomerID)
	if !ok {
		return Quote{}, domain.NotFound("customer")
	}

	if !s.policy.IsEligible(customer, application.Today(s.clock)) {
		return Quote{}, domain.NewError("customer.notEligible", "The customer may not hold this product.")
	}

	tier := s.policy.TierFor(customer, request.Amount)
	review := s.policy.NeedsManualReview(customer, request.Amount)
	apr := s.calculator.APR(customer.Risk, request.TermMonths) - s.policy.TierDiscount(tier)
	payment := s.calculator.MonthlyPayment(request.Amount, request.TermMonths, apr)
	if !s.calculator.IsAffordable(payment, customer.MonthlyIncome) {
		return Quote{}, domain.NewError("loan.unaffordable", fmt.Sprintf("A payment of %s is too high for the income.", payment))
	}

	return Quote{customer.ID, request.Amount, request.TermMonths, apr, payment, tier, review}, nil
}

// Open quotes, then books the contract on a new account and tells the customer.
func (s *Service) Open(request application.ProductRequest) (application.ProductContract, error) {
	quote, err := s.Quote(request)
	if err != nil {
		return application.ProductContract{}, err
	}

	if quote.ManualReview {
		return application.ProductContract{}, domain.NewError("review.required", "The request needs a manual review.")
	}

	today := application.Today(s.clock)
	account := domain.NewAccount(uuid.New(), request.CustomerID, ProductCode, request.Currency, today, 0)
	s.accounts.Add(account)
	if err := account.ChangeOverdraft(request.Amount); err != nil {
		return application.ProductContract{}, err
	}

	if _, err := s.post(account, request.Amount, domain.KindPayment, "Loan disbursement"); err != nil {
		return application.ProductContract{}, err
	}

	contract := application.ProductContract{
		ID:         uuid.New(),
		CustomerID: request.CustomerID,
		AccountID:  account.ID,
		Product:    ProductCode,
		Amount:     request.Amount,
		TermMonths: request.TermMonths,
		Rate:       quote.Rate,
		Tier:       quote.Tier,
		StartsOn:   today,
	}
	s.contracts.Add(contract)
	s.notifications.Send(request.CustomerID, ProductCode+".opened", map[string]string{
		"amount": request.Amount.String(),
		"rate":   quote.Rate.Percent(),
		"tier":   quote.Tier.String(),
	})
	return contract, nil
}

// Portfolio adds up the active contracts.
func (s *Service) Portfolio() domain.Amount {
	today := application.Today(s.clock)
	var total domain.Amount
	for _, contract := range s.contracts.All() {
		if contract.IsActiveOn(today) {
			total += contract.Amount
		}
	}

	return total
}

// TierMix counts the contracts by tier.
func (s *Service) TierMix() map[domain.ProductTier]int {
	mix := map[domain.ProductTier]int{}
	for _, contract := range s.contracts.All() {
		mix[contract.Tier]++
	}

	return mix
}

// ApplyMonthEnd books the instalment and interest of a month on every active contract with an open account.
func (s *Service) ApplyMonthEnd(monthEnd domain.Date) (application.MonthEndResult, error) {
	contracts := s.contracts.All()
	slices.SortStableFunc(contracts, func(a, b application.ProductContract) int {
		return cmp.Compare(a.StartsOn, b.StartsOn)
	})

	result := application.MonthEndResult{Product: ProductCode}
	for _, contract := range contracts {
		if !contract.IsActiveOn(monthEnd) {
			continue
		}

		account, ok := s.accounts.Get(contract.AccountID)
		if !ok || account.Status() != domain.StatusOpen {
			continue
		}

		result.Contracts++
		payment := s.calculator.MonthlyPayment(contract.Amount, contract.TermMonths, contract.Rate)
		debt := max(0, -account.Balance())
		interest := domain.Amount(domain.DivRound(int64(debt)*int64(contract.Rate), 12*domain.RateScale))
		bookedPayment, err := s.post(account, payment, domain.KindDeposit, "Instalment received")
		if err != nil {
			return application.MonthEndResult{}, err
		}

		result.Credited += bookedPayment

		bookedInterest, err := s.post(account, interest, domain.KindFee, "Loan interest")
		if err != nil {
			return application.MonthEndResult{}, err
		}

		result.Charged += bookedInterest

	}

	return result, nil
}

// post books an amount, a debit up to what is available, and returns what was booked.
func (s *Service) post(account *domain.Account, amount domain.Amount, kind domain.EntryKind, description string) (domain.Amount, error) {
	isCredit := kind == domain.KindDeposit || kind == domain.KindInterest || kind == domain.KindTransferIn
	booked := amount
	if !isCredit {
		booked = min(amount, account.Available())
	}

	if booked <= 0 {
		return 0, nil
	}

	var err error
	if isCredit {
		err = account.Credit(booked)
	} else {
		err = account.Debit(booked)
	}

	if err != nil {
		return 0, err
	}

	s.ledger.Post(domain.LedgerEntry{
		ID:          uuid.New(),
		AccountID:   account.ID,
		Amount:      booked,
		Currency:    account.Currency,
		Kind:        kind,
		BookedAt:    s.clock.Now(),
		Description: description,
	})
	return booked, nil
}
