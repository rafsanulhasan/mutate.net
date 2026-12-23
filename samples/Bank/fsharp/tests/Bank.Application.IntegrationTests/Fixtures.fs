namespace Bank.Application.IntegrationTests

open System
open Bank.Application
open Bank.Application.Customers
open Bank.Domain
open Bank.Infrastructure
open Xunit

[<RequireQualifiedAccess>]
module Outcome =
    /// The value of an outcome that must be a success.
    let value (outcome: Outcome<'T>) =
        match outcome with
        | Ok value -> value
        | Error errors -> failwithf "Refused with %s" (errors |> List.map _.Code |> String.concat ", ")

    let errors (outcome: Outcome<'T>) =
        match outcome with
        | Ok _ -> []
        | Error errors -> errors

[<RequireQualifiedAccess>]
module Request =
    let create customerId amount term =
        {
            CustomerId = customerId
            Amount = amount
            TermMonths = term
            Currency = "EUR"
            Purpose = None
        }

/// A bank over the in-memory infrastructure, with a fixed clock and a delay on every repository call.
type TestBank(latency: TimeSpan) =
    let bank =
        InMemoryBank
            {
                Latency = latency
                FixedNow = Some TestBank.Now
            }

    static member Now = DateTimeOffset(2026, 6, 15, 10, 0, 0, TimeSpan.Zero)

    member _.Services = bank.Services

    member _.Ports = bank.Ports

    member _.Notifications = bank.Notifications

    member _.NewCustomer(?country, ?segment, ?income, ?birthYear) =
        bank.Services.Customers.Register
            {
                Name = "Customer " + Guid.NewGuid().ToString("N").Substring(0, 8)
                DateOfBirth = DateOnly(defaultArg birthYear 1985, 3, 1)
                Country = defaultArg country "NL"
                Segment = defaultArg segment Segment.Retail
                MonthlyIncome = defaultArg income 4000m
            }
        |> Outcome.value

    member _.Account id = (bank.Ports.Accounts.Get id).Value

    /// A small book of customers and products.
    member this.Seed() =
        for i in 0..5 do
            let customer =
                this.NewCustomer(
                    segment = (if i % 3 = 0 then Segment.Premier else Segment.Retail),
                    income = 3000m + decimal i * 500m
                )

            this.Services.Savings.Open(Request.create customer.Id (1500m + decimal i * 1000m) 0)
            |> Outcome.value
            |> ignore

            this.Services.Payments.Open(Request.create customer.Id 250m 0)
            |> Outcome.value
            |> ignore

/// The bank that most tests share, seeded with a small book.
type BankFixture() as this =
    inherit TestBank(TimeSpan.Zero)
    do this.Seed()

/// An empty bank with a database-like delay on every repository call: integration tests of 50 to 200 ms.
type SlowBankFixture() =
    inherit TestBank(TimeSpan.FromMilliseconds 12L)

/// A bank with nothing in it.
type EmptyBankFixture() =
    inherit TestBank(TimeSpan.Zero)

/// For end-to-end tests that open every product: a short delay, as against a local database.
type EndToEndFixture() as this =
    inherit TestBank(TimeSpan.FromMilliseconds 2L)
    do this.Seed()

[<CollectionDefinition("Bank")>]
type BankCollection() =
    interface ICollectionFixture<BankFixture>
