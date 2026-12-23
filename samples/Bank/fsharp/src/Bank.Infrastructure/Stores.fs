namespace Bank.Infrastructure

open System
open System.Collections.Concurrent
open System.Threading
open Bank.Application
open Bank.Domain

/// A thread-safe in-memory table with an optional simulated latency.
[<Sealed>]
type InMemoryStore<'T>(options: InfrastructureOptions) =
    let items = ConcurrentDictionary<Guid, 'T>()

    let delay () =
        if options.Latency > TimeSpan.Zero then
            Thread.Sleep options.Latency

    member _.Find id =
        delay ()

        match items.TryGetValue id with
        | true, item -> Some item
        | _ -> None

    member _.Put(id, item) =
        delay ()
        items[id] <- item

    member _.Where predicate =
        delay ()
        items.Values |> Seq.filter predicate |> List.ofSeq

    member this.All() = this.Where(fun _ -> true)

[<Sealed>]
type InMemoryCustomerRepository(options) =
    let store = InMemoryStore<Customer> options

    interface ICustomerRepository with
        member _.Get id = store.Find id
        member _.Add customer = store.Put(customer.Id, customer)
        member _.Update customer = store.Put(customer.Id, customer)
        member _.All() = store.All()

[<Sealed>]
type InMemoryAccountRepository(options) =
    let store = InMemoryStore<Account> options

    interface IAccountRepository with
        member _.Get id = store.Find id
        member _.Add account = store.Put(account.Id, account)

        member _.ByCustomer customerId =
            store.Where(fun account -> account.CustomerId = customerId)

        member _.All() = store.All()

[<Sealed>]
type InMemoryLedger(options) =
    let store = InMemoryStore<LedgerEntry> options

    interface ILedger with
        member _.Post entry = store.Put(entry.Id, entry)

        member _.ForAccount accountId =
            store.Where(fun entry -> entry.AccountId = accountId) |> List.sortBy _.BookedAt

[<Sealed>]
type InMemoryContractRepository(product: string, options) =
    let store = InMemoryStore<ProductContract> options

    interface IContractRepository with
        member _.Product = product
        member _.Add contract = store.Put(contract.Id, contract)
        member _.All() = store.All()

        member _.ByCustomer customerId =
            store.Where(fun contract -> contract.CustomerId = customerId)

type SentNotification =
    {
        Customer: Guid
        Template: string
        Values: Map<string, string>
    }

/// Keeps sent notifications, so tests and the back office can read them.
[<Sealed>]
type InMemoryNotificationSender() =
    let sent = ConcurrentQueue<SentNotification>()

    member _.Sent = List.ofSeq sent

    interface INotificationSender with
        member _.Send(customerId, template, values) =
            sent.Enqueue
                {
                    Customer = customerId
                    Template = template
                    Values = values
                }

[<Sealed>]
type StaticExchangeRates() =
    static let toEuro =
        Map [ "USD", 0.92m; "GBP", 1.17m; "CHF", 1.05m; "SEK", 0.087m; "JPY", 0.0061m ]

    interface IExchangeRates with
        member _.Rate(source, target) =
            if source = target then
                Some 1m
            else
                match source, target with
                | _, "EUR" -> toEuro |> Map.tryFind source
                | "EUR", _ ->
                    toEuro
                    |> Map.tryFind target
                    |> Option.map (fun rate -> Math.Round(1m / rate, 6))
                | _ ->
                    match Map.tryFind source toEuro, Map.tryFind target toEuro with
                    | Some sourceRate, Some targetRate -> Some(Math.Round(sourceRate / targetRate, 6))
                    | _ -> None

[<Sealed>]
type Clock(options: InfrastructureOptions) =
    interface IClock with
        member _.Now =
            match options.FixedNow with
            | Some now -> now
            | None -> DateTimeOffset.UtcNow
