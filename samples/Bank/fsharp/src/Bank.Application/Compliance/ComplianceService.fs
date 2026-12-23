namespace Bank.Application.Compliance

open System
open System.Globalization
open Bank.Application
open Bank.Domain
open Bank.Domain.Products

type ComplianceQuote =
    {
        CustomerId: Guid
        Amount: decimal
        TermMonths: int
        Rate: decimal
        MonthlyAmount: decimal
        Tier: ProductTier
        ManualReview: bool
    }

[<RequireQualifiedAccess>]
module ComplianceProduct =
    [<Literal>]
    let Code = "COM10"

/// Quotes, opens and services compliance contracts.
[<Sealed>]
type ComplianceService
    (
        customers: ICustomerRepository,
        accounts: IAccountRepository,
        ledger: ILedger,
        stores: IContractRepository list,
        notifications: INotificationSender,
        clock: IClock
    ) =
    let store =
        stores |> List.find (fun store -> store.Product = ComplianceProduct.Code)

    /// Books an amount, a debit up to what is available, and returns what was booked.
    let post (account: Account) amount (kind: EntryKind) description =
        let booked =
            if kind.IsCredit then
                amount
            else
                min amount account.Available

        if booked <= 0m then
            0m
        else
            if kind.IsCredit then
                account.Credit booked
            else
                account.Debit booked

            ledger.Post
                {
                    Id = Guid.NewGuid()
                    AccountId = account.Id
                    Amount = booked
                    Currency = account.Currency
                    Kind = kind
                    BookedAt = clock.Now
                    Description = description
                }

            booked

    let quote (request: ProductRequest) (customer: Customer) : Outcome<ComplianceQuote> =
        let tier = CompliancePolicy.tierFor customer request.Amount
        let review = CompliancePolicy.needsManualReview customer request.Amount
        let isForeign = customer.Country <> "NL"
        let held = accounts.ByCustomer customer.Id

        let ageDays =
            match held with
            | [] -> 0
            | _ ->
                held
                |> List.map (fun account -> clock.Today.DayNumber - account.OpenedOn.DayNumber)
                |> List.max

        let score =
            ComplianceCalculator.score
                {
                    Amount = request.Amount
                    CountryMismatch = isForeign
                    NewDevice = held.IsEmpty
                    RecentAttempts = 0
                    AccountAgeDays = ageDays
                }

        match ComplianceCalculator.decide score with
        | Decision.Block -> Outcome.fail "risk.blocked" $"Blocked with a score of {score}."
        | decision ->
            Ok
                {
                    CustomerId = customer.Id
                    Amount = request.Amount
                    TermMonths = request.TermMonths
                    Rate = decimal score / 100m
                    MonthlyAmount = ComplianceCalculator.fee request.Amount isForeign
                    Tier = tier
                    ManualReview = review || decision = Decision.Review
                }

    let openAccount (request: ProductRequest) (quote: ComplianceQuote) =
        let account =
            Account(Guid.NewGuid(), request.CustomerId, ComplianceProduct.Code, request.Currency, clock.Today)

        accounts.Add account
        post account request.Amount EntryKind.Deposit "Funding" |> ignore
        post account quote.MonthlyAmount EntryKind.Fee "Set-up charge" |> ignore

        let contract =
            {
                Id = Guid.NewGuid()
                CustomerId = request.CustomerId
                AccountId = account.Id
                Product = ComplianceProduct.Code
                Amount = request.Amount
                TermMonths = request.TermMonths
                Rate = quote.Rate
                Tier = quote.Tier
                StartsOn = clock.Today
            }

        store.Add contract

        notifications.Send(
            request.CustomerId,
            "COM10.opened",
            Map
                [
                    "amount", request.Amount.ToString("F2", CultureInfo.InvariantCulture)
                    "rate", quote.Rate.ToString("P2", CultureInfo.InvariantCulture)
                    "tier", string quote.Tier
                ]
        )

        contract

    member _.Quote(request: ProductRequest) : Outcome<ComplianceQuote> =
        match ComplianceValidator.validate request with
        | [] ->
            match customers.Get request.CustomerId with
            | None -> Outcome.notFound "customer"
            | Some customer when not (CompliancePolicy.isEligible customer clock.Today) ->
                Outcome.fail "customer.notEligible" "The customer may not hold this product."
            | Some customer -> quote request customer
        | errors -> Error errors

    member this.Open(request: ProductRequest) : Outcome<ProductContract> =
        match this.Quote request with
        | Error errors -> Error errors
        | Ok quote when quote.ManualReview -> Outcome.fail "review.required" "The request needs a manual review."
        | Ok quote -> Ok(openAccount request quote)

    /// The total amount of the active contracts.
    member _.Portfolio() =
        store.All()
        |> List.filter (fun contract -> contract.IsActiveOn clock.Today)
        |> List.sumBy _.Amount

    /// The number of contracts in each tier, from low to high.
    member _.TierMix() =
        store.All() |> List.countBy _.Tier |> List.sortBy fst

    interface IMonthEndParticipant with
        member _.Product = ComplianceProduct.Code

        member _.ApplyMonthEnd monthEnd =
            let mutable credited = 0m
            let mutable charged = 0m
            let mutable count = 0

            let active =
                store.All()
                |> List.filter (fun contract -> contract.IsActiveOn monthEnd)
                |> List.sortBy _.StartsOn

            for contract in active do
                match accounts.Get contract.AccountId with
                | Some account when account.Status = AccountStatus.Open ->
                    count <- count + 1

                    let volume =
                        ledger.ForAccount account.Id
                        |> List.filter (fun entry -> not entry.Kind.IsCredit && entry.Kind <> EntryKind.Fee)
                        |> List.sumBy _.Amount

                    if volume > 0m then
                        let fee = ComplianceCalculator.fee volume false
                        charged <- charged + post account fee EntryKind.Fee "Monthly service charge"
                | _ -> ()

            {
                Product = ComplianceProduct.Code
                Contracts = count
                Credited = credited
                Charged = charged
            }
