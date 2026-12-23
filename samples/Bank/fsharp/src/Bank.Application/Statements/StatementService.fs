namespace Bank.Application.Statements

open System
open System.Globalization
open Bank.Application
open Bank.Domain

type StatementLine =
    {
        Date: DateOnly
        Description: string
        Amount: decimal
        Balance: decimal
    }

type Statement =
    {
        AccountId: Guid
        Year: int
        Month: int
        Opening: decimal
        Closing: decimal
        Credits: decimal
        Debits: decimal
        Lines: StatementLine list
        ByKind: Map<EntryKind, decimal>
    }

/// Builds monthly statements from the ledger.
[<Sealed>]
type StatementService(accounts: IAccountRepository, ledger: ILedger) =
    static let dateOf (entry: LedgerEntry) =
        DateOnly.FromDateTime entry.BookedAt.UtcDateTime

    static let amount (value: decimal) =
        value.ToString("N2", CultureInfo.InvariantCulture)

    let build accountId year month =
        let first = DateOnly(year, month, 1)
        let next = first.AddMonths 1
        let entries = ledger.ForAccount accountId

        let opening =
            entries
            |> List.filter (fun entry -> dateOf entry < first)
            |> List.sumBy _.SignedAmount

        let inMonth =
            entries
            |> List.filter (fun entry -> dateOf entry >= first && dateOf entry < next)
            |> List.sortBy _.BookedAt

        let lines, closing =
            (opening, inMonth)
            ||> List.mapFold (fun balance entry ->
                let balance = balance + entry.SignedAmount

                {
                    Date = dateOf entry
                    Description = entry.Description
                    Amount = entry.SignedAmount
                    Balance = balance
                },
                balance)

        let credits, debits = inMonth |> List.partition _.Kind.IsCredit

        {
            AccountId = accountId
            Year = year
            Month = month
            Opening = opening
            Closing = closing
            Credits = credits |> List.sumBy _.Amount
            Debits = debits |> List.sumBy _.Amount
            Lines = lines
            ByKind =
                inMonth
                |> List.groupBy _.Kind
                |> List.map (fun (kind, entries) -> kind, entries |> List.sumBy _.Amount)
                |> Map.ofList
        }

    member _.Build(accountId, year, month) : Outcome<Statement> =
        if month < 1 || month > 12 then
            Outcome.fail "month.invalid" "The month must be 1 to 12."
        else
            match accounts.Get accountId with
            | None -> Outcome.notFound "account"
            | Some _ -> Ok(build accountId year month)

    static member Render(statement: Statement) =
        let lines =
            [
                $"Statement {statement.Year}-{statement.Month:D2}"
                $"Opening balance {amount statement.Opening}"
                for line in statement.Lines do
                    let date = line.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                    $"{date} {line.Description, -30} {amount line.Amount, 12} {amount line.Balance, 12}"
                $"Closing balance {amount statement.Closing}"
            ]

        lines |> List.map (fun line -> line + Environment.NewLine) |> String.concat ""
