namespace Bank.Application.TermDeposit

open System
open System.Globalization
open Bank.Application
open Bank.Domain
open Bank.Domain.Products

type TermDepositQuote =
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
module TermDepositProduct =
    [<Literal>]
    let Code = "TER11"

/// Quotes, opens and services term deposit contracts.
[<Sealed>]
type TermDepositService
    (
        customers: ICustomerRepository,
        accounts: IAccountRepository,
        ledger: ILedger,
        stores: IContractRepository list,
        notifications: INotificationSender,
        clock: IClock
    ) =
    let store =
        stores |> List.find (fun store -> store.Product = TermDepositProduct.Code)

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

    let quote (request: ProductRequest) (customer: Customer) : Outcome<TermDepositQuote> =
        let tier = TermDepositPolicy.tierFor customer request.Amount
        let review = TermDepositPolicy.needsManualReview customer request.Amount

        let monthly =
            TermDepositCalculator.monthlyInterest request.Amount request.TermMonths

        let rate =
            TermDepositCalculator.annualRate request.Amount request.TermMonths
            + TermDepositPolicy.tierDiscount tier / 4m

        Ok
            {
                CustomerId = customer.Id
                Amount = request.Amount
                TermMonths = request.TermMonths
                Rate = rate
                MonthlyAmount = monthly
                Tier = tier
                ManualReview = review
            }

    let openAccount (request: ProductRequest) (quote: TermDepositQuote) =
        let account =
            Account(Guid.NewGuid(), request.CustomerId, TermDepositProduct.Code, request.Currency, clock.Today)

        accounts.Add account
        post account request.Amount EntryKind.Deposit "Opening deposit" |> ignore

        let contract =
            {
                Id = Guid.NewGuid()
                CustomerId = request.CustomerId
                AccountId = account.Id
                Product = TermDepositProduct.Code
                Amount = request.Amount
                TermMonths = request.TermMonths
                Rate = quote.Rate
                Tier = quote.Tier
                StartsOn = clock.Today
            }

        store.Add contract

        notifications.Send(
            request.CustomerId,
            "TER11.opened",
            Map
                [
                    "amount", request.Amount.ToString("F2", CultureInfo.InvariantCulture)
                    "rate", quote.Rate.ToString("P2", CultureInfo.InvariantCulture)
                    "tier", string quote.Tier
                ]
        )

        contract

    member _.Quote(request: ProductRequest) : Outcome<TermDepositQuote> =
        match TermDepositValidator.validate request with
        | [] ->
            match customers.Get request.CustomerId with
            | None -> Outcome.notFound "customer"
            | Some customer when not (TermDepositPolicy.isEligible customer clock.Today) ->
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
        member _.Product = TermDepositProduct.Code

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

                    let tenure =
                        (monthEnd.Year - contract.StartsOn.Year) * 12 + monthEnd.Month
                        - contract.StartsOn.Month

                    let transactions =
                        ledger.ForAccount account.Id
                        |> List.filter (fun entry ->
                            match entry.Kind with
                            | EntryKind.Withdrawal
                            | EntryKind.TransferOut
                            | EntryKind.Payment -> true
                            | _ -> false)
                        |> List.length

                    let interest = TermDepositCalculator.monthlyInterest account.Balance tenure
                    let fee = TermDepositCalculator.fee account.Balance transactions
                    credited <- credited + post account interest EntryKind.Interest "Monthly interest"
                    charged <- charged + post account fee EntryKind.Fee "Monthly fee"
                | _ -> ()

            {
                Product = TermDepositProduct.Code
                Contracts = count
                Credited = credited
                Charged = charged
            }
