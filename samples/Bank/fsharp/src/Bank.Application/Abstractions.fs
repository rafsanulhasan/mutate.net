namespace Bank.Application

open System
open Bank.Domain

type IClock =
    abstract Now: DateTimeOffset

[<AutoOpen>]
module ClockExtensions =
    type IClock with
        member this.Today = DateOnly.FromDateTime this.Now.UtcDateTime

type ICustomerRepository =
    abstract Get: id: Guid -> Customer option
    abstract Add: customer: Customer -> unit
    abstract Update: customer: Customer -> unit
    abstract All: unit -> Customer list

type IAccountRepository =
    abstract Get: id: Guid -> Account option
    abstract Add: account: Account -> unit
    abstract ByCustomer: customerId: Guid -> Account list
    abstract All: unit -> Account list

type ILedger =
    abstract Post: entry: LedgerEntry -> unit
    abstract ForAccount: accountId: Guid -> LedgerEntry list

type INotificationSender =
    abstract Send: customerId: Guid * template: string * values: Map<string, string> -> unit

type IExchangeRates =
    abstract Rate: source: string * target: string -> decimal option

/// A product held by a customer, kept by the product's own repository.
type ProductContract =
    {
        Id: Guid
        CustomerId: Guid
        AccountId: Guid
        Product: string
        Amount: decimal
        TermMonths: int
        Rate: decimal
        Tier: ProductTier
        StartsOn: DateOnly
    }

    member this.EndsOn =
        if this.TermMonths = 0 then
            DateOnly.MaxValue
        else
            this.StartsOn.AddMonths this.TermMonths

    member this.IsActiveOn day =
        day >= this.StartsOn && day < this.EndsOn

type IContractRepository =
    abstract Product: string
    abstract Add: contract: ProductContract -> unit
    abstract All: unit -> ProductContract list
    abstract ByCustomer: customerId: Guid -> ProductContract list

type MonthEndResult =
    {
        Product: string
        Contracts: int
        Credited: decimal
        Charged: decimal
    }

    member this.Net = this.Credited - this.Charged

/// A product that takes part in month-end processing.
type IMonthEndParticipant =
    abstract Product: string
    abstract ApplyMonthEnd: monthEnd: DateOnly -> MonthEndResult
