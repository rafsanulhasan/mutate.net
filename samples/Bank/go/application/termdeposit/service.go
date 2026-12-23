// Package termdeposit prices, opens and services the Term Deposit product, on which the bank pays interest.
package termdeposit

import (
	"cmp"
	"slices"

	"github.com/google/uuid"

	"example.com/bank/application"
	"example.com/bank/domain"
	"example.com/bank/domain/products"
)

// ProductCode is the code of the product.
const ProductCode = "TER11"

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

// Service quotes, opens and services Term Deposit contracts.
type Service struct {
	customers     application.CustomerRepository
	accounts      application.AccountRepository
	ledger        application.Ledger
	contracts     application.ContractRepository
	notifications application.NotificationSender
	clock         application.Clock
	policy        products.TermDepositPolicy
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
	discount := s.policy.TierDiscount(tier) / 4
	rate := s.calculator.AnnualRate(request.Amount, request.TermMonths) + discount
	monthly := s.calculator.MonthlyInterest(request.Amount, request.TermMonths)
	return Quote{customer.ID, request.Amount, request.TermMonths, rate, monthly, tier, review}, nil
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
	if err := s.post(account, request.Amount, domain.KindDeposit, "Opening deposit"); err != nil {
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

// ApplyMonthEnd books the interest and fees of a month on every active contract with an open account.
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
		tenure := (monthEnd.Year()-contract.StartsOn.Year())*12 + int(monthEnd.Month()-contract.StartsOn.Month())
		interest := s.calculator.MonthlyInterest(account.Balance(), tenure)
		transactions := 0
		for _, entry := range s.ledger.ForAccount(account.ID) {
			if entry.Kind == domain.KindWithdrawal || entry.Kind == domain.KindTransferOut || entry.Kind == domain.KindPayment {
				transactions++
			}
		}

		fee := s.calculator.Fee(account.Balance(), transactions)
		if err := s.post(account, interest, domain.KindInterest, "Monthly interest"); err != nil {
			return application.MonthEndResult{}, err
		}

		if err := s.post(account, fee, domain.KindFee, "Monthly fee"); err != nil {
			return application.MonthEndResult{}, err
		}

		result.Credited += interest
		result.Charged += fee
	}

	return result, nil
}

// post books an amount on the account and in the ledger; a debit takes no more than is available.
func (s *Service) post(account *domain.Account, amount domain.Amount, kind domain.EntryKind, description string) error {
	if amount <= 0 {
		return nil
	}

	var err error
	if kind == domain.KindDeposit || kind == domain.KindInterest || kind == domain.KindTransferIn {
		err = account.Credit(amount)
	} else {
		err = account.Debit(min(amount, max(0, account.Available())))
	}

	if err != nil {
		return err
	}

	s.ledger.Post(domain.LedgerEntry{
		ID:          uuid.New(),
		AccountID:   account.ID,
		Amount:      amount,
		Currency:    account.Currency,
		Kind:        kind,
		BookedAt:    s.clock.Now(),
		Description: description,
	})
	return nil
}
