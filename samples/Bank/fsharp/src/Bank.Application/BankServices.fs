namespace Bank.Application

open Bank.Application.Accounts
open Bank.Application.CarLoan
open Bank.Application.Checking
open Bank.Application.Compliance
open Bank.Application.CreditCard
open Bank.Application.Customers
open Bank.Application.ForeignExchange
open Bank.Application.Fraud
open Bank.Application.MonthEnd
open Bank.Application.Mortgage
open Bank.Application.Payments
open Bank.Application.PersonalLoan
open Bank.Application.Reporting
open Bank.Application.Rewards
open Bank.Application.Savings
open Bank.Application.Statements
open Bank.Application.TermDeposit
open Bank.Application.Transfers

/// What the services need from the outside, with one contract store for each product.
type BankPorts =
    {
        Clock: IClock
        Customers: ICustomerRepository
        Accounts: IAccountRepository
        Ledger: ILedger
        Contracts: IContractRepository list
        Notifications: INotificationSender
        Rates: IExchangeRates
    }

/// All services of the bank, wired together.
[<Sealed>]
type BankServices(ports: BankPorts) =
    let savings =
        SavingsService(ports.Customers, ports.Accounts, ports.Ledger, ports.Contracts, ports.Notifications, ports.Clock)

    let checking =
        CheckingService(
            ports.Customers,
            ports.Accounts,
            ports.Ledger,
            ports.Contracts,
            ports.Notifications,
            ports.Clock
        )

    let termDeposit =
        TermDepositService(
            ports.Customers,
            ports.Accounts,
            ports.Ledger,
            ports.Contracts,
            ports.Notifications,
            ports.Clock
        )

    let rewards =
        RewardsService(ports.Customers, ports.Accounts, ports.Ledger, ports.Contracts, ports.Notifications, ports.Clock)

    let mortgage =
        MortgageService(
            ports.Customers,
            ports.Accounts,
            ports.Ledger,
            ports.Contracts,
            ports.Notifications,
            ports.Clock
        )

    let personalLoan =
        PersonalLoanService(
            ports.Customers,
            ports.Accounts,
            ports.Ledger,
            ports.Contracts,
            ports.Notifications,
            ports.Clock
        )

    let carLoan =
        CarLoanService(ports.Customers, ports.Accounts, ports.Ledger, ports.Contracts, ports.Notifications, ports.Clock)

    let creditCard =
        CreditCardService(
            ports.Customers,
            ports.Accounts,
            ports.Ledger,
            ports.Contracts,
            ports.Notifications,
            ports.Clock
        )

    let payments =
        PaymentsService(
            ports.Customers,
            ports.Accounts,
            ports.Ledger,
            ports.Contracts,
            ports.Notifications,
            ports.Clock
        )

    let fraud =
        FraudService(ports.Customers, ports.Accounts, ports.Ledger, ports.Contracts, ports.Notifications, ports.Clock)

    let foreignExchange =
        ForeignExchangeService(
            ports.Customers,
            ports.Accounts,
            ports.Ledger,
            ports.Contracts,
            ports.Notifications,
            ports.Clock
        )

    let compliance =
        ComplianceService(
            ports.Customers,
            ports.Accounts,
            ports.Ledger,
            ports.Contracts,
            ports.Notifications,
            ports.Clock
        )

    /// The product codes, one contract store each.
    static member ProductCodes =
        [
            "SAV7"
            "CHE8"
            "TER11"
            "REW7"
            "MOR8"
            "PER12"
            "CAR7"
            "CRE10"
            "PAY8"
            "FRA5"
            "FOR15"
            "COM10"
        ]

    member val Accounts = AccountService(ports.Customers, ports.Accounts, ports.Ledger, ports.Clock)

    member val Customers = CustomerService(ports.Customers, ports.Accounts, ports.Clock)

    member val Transfers = TransferService(ports.Accounts, ports.Customers, ports.Ledger, ports.Rates, ports.Clock)

    member val Statements = StatementService(ports.Accounts, ports.Ledger)

    member val Reporting = ReportingService(ports.Contracts, ports.Customers, ports.Clock)

    member val MonthEnd =
        MonthEndProcessor(
            [
                savings
                checking
                termDeposit
                rewards
                mortgage
                personalLoan
                carLoan
                creditCard
                payments
                fraud
                foreignExchange
                compliance
            ],
            ports.Clock
        )

    member _.Savings = savings

    member _.Checking = checking

    member _.TermDeposit = termDeposit

    member _.Rewards = rewards

    member _.Mortgage = mortgage

    member _.PersonalLoan = personalLoan

    member _.CarLoan = carLoan

    member _.CreditCard = creditCard

    member _.Payments = payments

    member _.Fraud = fraud

    member _.ForeignExchange = foreignExchange

    member _.Compliance = compliance
