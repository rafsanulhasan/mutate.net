// Package bank wires the bank's services to an infrastructure in memory.
package bank

import (
	"example.com/bank/application"
	"example.com/bank/application/accounts"
	"example.com/bank/application/carloan"
	"example.com/bank/application/checking"
	"example.com/bank/application/compliance"
	"example.com/bank/application/creditcard"
	"example.com/bank/application/customers"
	"example.com/bank/application/foreignexchange"
	"example.com/bank/application/fraud"
	"example.com/bank/application/monthend"
	"example.com/bank/application/mortgage"
	"example.com/bank/application/payments"
	"example.com/bank/application/personalloan"
	"example.com/bank/application/reporting"
	"example.com/bank/application/rewards"
	"example.com/bank/application/savings"
	"example.com/bank/application/statements"
	"example.com/bank/application/termdeposit"
	"example.com/bank/application/transfers"
	"example.com/bank/infrastructure"
)

// ProductCodes lists the products, one contract store each.
var ProductCodes = []string{
	savings.ProductCode,
	checking.ProductCode,
	termdeposit.ProductCode,
	rewards.ProductCode,
	mortgage.ProductCode,
	personalloan.ProductCode,
	carloan.ProductCode,
	creditcard.ProductCode,
	payments.ProductCode,
	fraud.ProductCode,
	foreignexchange.ProductCode,
	compliance.ProductCode,
}

// Bank is every service, over one set of stores.
type Bank struct {
	CustomerRepository *infrastructure.CustomerRepository
	AccountRepository  *infrastructure.AccountRepository
	Ledger             *infrastructure.Ledger
	Notifications      *infrastructure.NotificationSender
	Contracts          map[string]application.ContractRepository

	Accounts   *accounts.Service
	Transfers  *transfers.Service
	Statements *statements.Service
	Customers  *customers.Service
	MonthEnd   *monthend.Processor
	Reporting  *reporting.Service

	Savings         *savings.Service
	Checking        *checking.Service
	TermDeposit     *termdeposit.Service
	Rewards         *rewards.Service
	Mortgage        *mortgage.Service
	PersonalLoan    *personalloan.Service
	CarLoan         *carloan.Service
	CreditCard      *creditcard.Service
	Payments        *payments.Service
	Fraud           *fraud.Service
	ForeignExchange *foreignexchange.Service
	Compliance      *compliance.Service
}

// New makes a bank with empty stores.
func New(options infrastructure.Options) *Bank {
	clock := infrastructure.NewClock(options)
	b := &Bank{
		CustomerRepository: infrastructure.NewCustomerRepository(options),
		AccountRepository:  infrastructure.NewAccountRepository(options),
		Ledger:             infrastructure.NewLedger(options),
		Notifications:      &infrastructure.NotificationSender{},
		Contracts:          map[string]application.ContractRepository{},
	}

	var stores []application.ContractRepository
	for _, product := range ProductCodes {
		store := infrastructure.NewContractRepository(product, options)
		b.Contracts[product] = store
		stores = append(stores, store)
	}

	b.Accounts = accounts.NewService(b.CustomerRepository, b.AccountRepository, b.Ledger, clock)
	b.Transfers = transfers.NewService(b.AccountRepository, b.CustomerRepository, b.Ledger, infrastructure.ExchangeRates{}, clock)
	b.Statements = statements.NewService(b.AccountRepository, b.Ledger)
	b.Customers = customers.NewService(b.CustomerRepository, b.AccountRepository, clock)
	b.Reporting = reporting.NewService(stores, b.CustomerRepository, clock)

	b.Savings = savings.NewService(b.CustomerRepository, b.AccountRepository, b.Ledger, b.Contracts[savings.ProductCode], b.Notifications, clock)
	b.Checking = checking.NewService(b.CustomerRepository, b.AccountRepository, b.Ledger, b.Contracts[checking.ProductCode], b.Notifications, clock)
	b.TermDeposit = termdeposit.NewService(b.CustomerRepository, b.AccountRepository, b.Ledger, b.Contracts[termdeposit.ProductCode], b.Notifications, clock)
	b.Rewards = rewards.NewService(b.CustomerRepository, b.AccountRepository, b.Ledger, b.Contracts[rewards.ProductCode], b.Notifications, clock)
	b.Mortgage = mortgage.NewService(b.CustomerRepository, b.AccountRepository, b.Ledger, b.Contracts[mortgage.ProductCode], b.Notifications, clock)
	b.PersonalLoan = personalloan.NewService(b.CustomerRepository, b.AccountRepository, b.Ledger, b.Contracts[personalloan.ProductCode], b.Notifications, clock)
	b.CarLoan = carloan.NewService(b.CustomerRepository, b.AccountRepository, b.Ledger, b.Contracts[carloan.ProductCode], b.Notifications, clock)
	b.CreditCard = creditcard.NewService(b.CustomerRepository, b.AccountRepository, b.Ledger, b.Contracts[creditcard.ProductCode], b.Notifications, clock)
	b.Payments = payments.NewService(b.CustomerRepository, b.AccountRepository, b.Ledger, b.Contracts[payments.ProductCode], b.Notifications, clock)
	b.Fraud = fraud.NewService(b.CustomerRepository, b.AccountRepository, b.Ledger, b.Contracts[fraud.ProductCode], b.Notifications, clock)
	b.ForeignExchange = foreignexchange.NewService(b.CustomerRepository, b.AccountRepository, b.Ledger, b.Contracts[foreignexchange.ProductCode], b.Notifications, clock)
	b.Compliance = compliance.NewService(b.CustomerRepository, b.AccountRepository, b.Ledger, b.Contracts[compliance.ProductCode], b.Notifications, clock)

	b.MonthEnd = monthend.NewProcessor([]application.MonthEndParticipant{
		b.Savings,
		b.Checking,
		b.TermDeposit,
		b.Rewards,
		b.Mortgage,
		b.PersonalLoan,
		b.CarLoan,
		b.CreditCard,
		b.Payments,
		b.Fraud,
		b.ForeignExchange,
		b.Compliance,
	}, clock)
	return b
}
