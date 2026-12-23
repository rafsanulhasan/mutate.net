namespace Bank.Application.Mortgage

open System
open System.Globalization
open Bank.Application
open Bank.Domain
open Bank.Domain.Products

type MortgageQuote =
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
module MortgageProduct =
    [<Literal>]
    let Code = "MOR8"

/// Quotes, opens and services mortgage contracts.
[<Sealed>]
type MortgageService
    (
        customers: ICustomerRepository,
        accounts: IAccountRepository,
        ledger: ILedger,
        stores: IContractRepository list,
        notifications: INotificationSender,
        clock: IClock
    ) =
    let store = stores |> List.find (fun store -> store.Product = MortgageProduct.Code)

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

    let quote (request: ProductRequest) (customer: Customer) : Outcome<MortgageQuote> =
        let tier = MortgagePolicy.tierFor customer request.Amount
        let review = MortgagePolicy.needsManualReview customer request.Amount

        let apr =
            MortgageCalculator.apr customer.Risk request.TermMonths
            - MortgagePolicy.tierDiscount tier

        let payment =
            MortgageCalculator.monthlyPayment request.Amount request.TermMonths apr

        if not (MortgageCalculator.isAffordable payment customer.MonthlyIncome) then
            Outcome.fail "loan.unaffordable" $"A payment of {payment} is too high for the income."
        else
            Ok
                {
                    CustomerId = customer.Id
                    Amount = request.Amount
                    TermMonths = request.TermMonths
                    Rate = apr
                    MonthlyAmount = payment
                    Tier = tier
                    ManualReview = review
                }

    let openAccount (request: ProductRequest) (quote: MortgageQuote) =
        let account =
            Account(Guid.NewGuid(), request.CustomerId, MortgageProduct.Code, request.Currency, clock.Today)

        accounts.Add account
        account.ChangeOverdraft request.Amount
        post account request.Amount EntryKind.Payment "Loan disbursement" |> ignore

        let contract =
            {
                Id = Guid.NewGuid()
                CustomerId = request.CustomerId
                AccountId = account.Id
                Product = MortgageProduct.Code
                Amount = request.Amount
                TermMonths = request.TermMonths
                Rate = quote.Rate
                Tier = quote.Tier
                StartsOn = clock.Today
            }

        store.Add contract

        notifications.Send(
            request.CustomerId,
            "MOR8.opened",
            Map
                [
                    "amount", request.Amount.ToString("F2", CultureInfo.InvariantCulture)
                    "rate", quote.Rate.ToString("P2", CultureInfo.InvariantCulture)
                    "tier", string quote.Tier
                ]
        )

        contract

    member _.Quote(request: ProductRequest) : Outcome<MortgageQuote> =
        match MortgageValidator.validate request with
        | [] ->
            match customers.Get request.CustomerId with
            | None -> Outcome.notFound "customer"
            | Some customer when not (MortgagePolicy.isEligible customer clock.Today) ->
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
        member _.Product = MortgageProduct.Code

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

                    let payment =
                        MortgageCalculator.monthlyPayment contract.Amount contract.TermMonths contract.Rate

                    let owed = max 0m -account.Balance
                    let interest = Math.Round(owed * contract.Rate / 12m, 2)
                    credited <- credited + post account payment EntryKind.Deposit "Instalment received"
                    charged <- charged + post account interest EntryKind.Fee "Loan interest"
                | _ -> ()

            {
                Product = MortgageProduct.Code
                Contracts = count
                Credited = credited
                Charged = charged
            }
