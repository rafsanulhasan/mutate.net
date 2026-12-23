namespace Bank.Infrastructure

open Bank.Application

/// The whole bank over the in-memory infrastructure.
[<Sealed>]
type InMemoryBank(options: InfrastructureOptions) =
    let notifications = InMemoryNotificationSender()

    let ports =
        {
            Clock = Clock options
            Customers = InMemoryCustomerRepository options
            Accounts = InMemoryAccountRepository options
            Ledger = InMemoryLedger options
            Contracts =
                [
                    for product in BankServices.ProductCodes -> InMemoryContractRepository(product, options)
                ]
            Notifications = notifications
            Rates = StaticExchangeRates()
        }

    let services = BankServices ports

    member _.Ports = ports

    member _.Services = services

    member _.Notifications = notifications
