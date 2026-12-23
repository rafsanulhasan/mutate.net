namespace Bank.Application.Accounts

open System
open Bank.Application
open Bank.Domain

type AccountSummary =
    {
        Id: Guid
        Product: string
        Currency: string
        Balance: decimal
        Available: decimal
        Status: AccountStatus
    }

/// Opens accounts and books deposits and withdrawals.
[<Sealed>]
type AccountService(customers: ICustomerRepository, accounts: IAccountRepository, ledger: ILedger, clock: IClock) =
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

    let withdrawnToday accountId =
        ledger.ForAccount accountId
        |> List.filter (fun entry ->
            entry.Kind = EntryKind.Withdrawal
            && DateOnly.FromDateTime entry.BookedAt.UtcDateTime = clock.Today)
        |> List.sumBy _.Amount

    static member DailyWithdrawalLimit = 5000m

    member _.Open(customerId, product, currency, overdraft) : Outcome<Account> =
        match customers.Get customerId with
        | None -> Outcome.notFound "customer"
        | Some _ when not (Currencies.isSupported currency) ->
            Outcome.fail "currency.unsupported" $"{currency} is not supported."
        | Some customer when
            overdraft > 0m
            && (customer.Risk >= RiskRating.High || not (customer.IsAdultOn clock.Today))
            ->
            Outcome.fail "overdraft.notAllowed" "No overdraft for this customer."
        | Some _ ->
            let existing =
                accounts.ByCustomer customerId
                |> List.filter (fun account -> account.Status <> AccountStatus.Closed)

            if existing.Length >= 10 then
                Outcome.fail "account.tooMany" "A customer may hold at most 10 open accounts."
            else
                let account =
                    Account(Guid.NewGuid(), customerId, product, currency, clock.Today, overdraft)

                accounts.Add account
                Ok account

    /// Books a deposit and returns the new balance.
    member _.Deposit(accountId, amount, description) : Outcome<decimal> =
        if amount <= 0m then
            Outcome.fail "amount.positive" "The amount must be positive."
        else
            match accounts.Get accountId with
            | None -> Outcome.notFound "account"
            | Some account when account.Status <> AccountStatus.Open ->
                Outcome.fail "account.notOpen" $"The account is {account.Status}."
            | Some account ->
                account.Credit amount
                post account amount EntryKind.Deposit description
                Ok account.Balance

    /// Books a withdrawal and returns the new balance.
    member _.Withdraw(accountId, amount, description) : Outcome<decimal> =
        if amount <= 0m then
            Outcome.fail "amount.positive" "The amount must be positive."
        else
            match accounts.Get accountId with
            | None -> Outcome.notFound "account"
            | Some account when account.Status <> AccountStatus.Open ->
                Outcome.fail "account.notOpen" $"The account is {account.Status}."
            | Some account ->
                if withdrawnToday accountId + amount > AccountService.DailyWithdrawalLimit then
                    Outcome.fail
                        "limit.daily"
                        $"The daily limit of {AccountService.DailyWithdrawalLimit} would be exceeded."
                elif amount > account.Available then
                    Outcome.fail "funds.insufficient" $"Only {account.Available} is available."
                else
                    account.Debit amount
                    post account amount EntryKind.Withdrawal description
                    Ok account.Balance

    member _.Summaries customerId =
        accounts.ByCustomer customerId
        |> List.filter (fun account -> account.Status <> AccountStatus.Closed)
        |> List.sortByDescending _.Balance
        |> List.sortBy _.Product
        |> List.map (fun account ->
            {
                Id = account.Id
                Product = account.Product
                Currency = account.Currency
                Balance = account.Balance
                Available = account.Available
                Status = account.Status
            })

    member _.Close accountId : Outcome<unit> =
        match accounts.Get accountId with
        | None -> Outcome.notFound "account"
        | Some account when account.Balance <> 0m ->
            Outcome.fail "account.notEmpty" "Empty the account before closing it."
        | Some account ->
            account.Close()
            Ok()
