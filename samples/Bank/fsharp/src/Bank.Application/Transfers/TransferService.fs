namespace Bank.Application.Transfers

open System
open Bank.Application
open Bank.Domain

type TransferRequest =
    {
        From: Guid
        To: Guid
        Amount: decimal
        Reference: string
        Instant: bool
    }

type TransferReceipt =
    {
        Id: Guid
        Debited: decimal
        Credited: decimal
        Fee: decimal
        Rate: decimal
    }

[<RequireQualifiedAccess>]
module TransferTerms =
    let InstantFee = 0.50m
    let ForeignFeeRate = 0.0025m
    let MinimumForeignFee = 2.00m
    let LargeTransfer = 15000m

/// Moves money between accounts, across currencies, with fees and limits.
[<Sealed>]
type TransferService
    (accounts: IAccountRepository, customers: ICustomerRepository, ledger: ILedger, rates: IExchangeRates, clock: IClock)
    =
    let post (account: Account) amount kind description =
        ledger.Post
            {
                Id = Guid.NewGuid()
                AccountId = account.Id
                Amount = amount
                Currency = account.Currency
                Kind = kind
                BookedAt = clock.Now
                Description = description
            }

    let book (request: TransferRequest) (source: Account) (target: Account) rate fee =
        let debit = request.Amount + fee

        let credit =
            Math.Round(request.Amount * rate, Currencies.decimalPlaces target.Currency)

        if debit > source.Available then
            Outcome.fail "funds.insufficient" $"Only {source.Available} is available."
        elif credit <= 0m then
            Outcome.fail "amount.tooSmall" $"The amount is nothing in {target.Currency}."
        else
            source.Debit debit
            target.Credit credit
            post source request.Amount EntryKind.TransferOut request.Reference

            if fee > 0m then
                post source fee EntryKind.Fee "Transfer fee"

            post target credit EntryKind.TransferIn request.Reference

            Ok
                {
                    Id = Guid.NewGuid()
                    Debited = debit
                    Credited = credit
                    Fee = fee
                    Rate = rate
                }

    /// Works out the rate and the fee, and books the transfer.
    let convert (request: TransferRequest) (source: Account) (target: Account) =
        let instantFee = if request.Instant then TransferTerms.InstantFee else 0m

        if source.Currency <> target.Currency then
            match rates.Rate(source.Currency, target.Currency) with
            | None -> Outcome.fail "fx.unavailable" $"No rate for {source.Currency}/{target.Currency}."
            | Some rate ->
                let foreignFee =
                    max TransferTerms.MinimumForeignFee (Math.Round(request.Amount * TransferTerms.ForeignFeeRate, 2))

                book request source target rate (instantFee + foreignFee)
        else
            book request source target 1m instantFee

    member _.Transfer(request: TransferRequest) : Outcome<TransferReceipt> =
        if request.Amount <= 0m then
            Outcome.fail "amount.positive" "The amount must be positive."
        elif request.From = request.To then
            Outcome.fail "transfer.sameAccount" "Pick two different accounts."
        elif String.IsNullOrWhiteSpace request.Reference || request.Reference.Length > 140 then
            Outcome.fail "reference.invalid" "A reference of 1 to 140 characters is required."
        else
            match accounts.Get request.From, accounts.Get request.To with
            | Some source, Some target when source.Status <> AccountStatus.Open || target.Status <> AccountStatus.Open ->
                Outcome.fail "account.notOpen" "Both accounts must be open."
            | Some source, Some target ->
                match customers.Get source.CustomerId with
                | None -> Outcome.notFound "customer"
                | Some owner when request.Amount >= TransferTerms.LargeTransfer && owner.Risk >= RiskRating.High ->
                    Outcome.fail "transfer.review" "Large transfers of high-risk customers need a review."
                | Some _ -> convert request source target
            | _ -> Outcome.notFound "account"

    /// Runs instant transfers first, and the smallest first among them and among the others.
    member this.Batch(requests: TransferRequest list) =
        requests
        |> List.sortBy _.Amount
        |> List.sortByDescending _.Instant
        |> List.map this.Transfer
