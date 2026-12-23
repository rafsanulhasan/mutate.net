namespace Bank.Application.MonthEnd

open System
open Bank.Application

type MonthEndReport =
    {
        MonthEnd: DateOnly
        Products: MonthEndResult list
        Duration: TimeSpan
    }

    member this.TotalCredited = this.Products |> List.sumBy _.Credited

    member this.TotalCharged = this.Products |> List.sumBy _.Charged

    member this.Contracts = this.Products |> List.sumBy _.Contracts

    member this.Largest =
        this.Products
        |> List.sortByDescending (fun product -> abs product.Net)
        |> List.tryHead

/// Runs month-end processing over every product, one after the other.
[<Sealed>]
type MonthEndProcessor(participants: IMonthEndParticipant list, clock: IClock) =
    member _.Run(monthEnd: DateOnly) =
        if monthEnd.AddDays(1).Day <> 1 then
            invalidArg (nameof monthEnd) "Month-end processing runs on the last day of a month."

        let started = clock.Now

        let results =
            participants
            |> List.sortBy _.Product
            |> List.map (fun participant -> participant.ApplyMonthEnd monthEnd)

        {
            MonthEnd = monthEnd
            Products = results
            Duration = clock.Now - started
        }

    static member LastDayOf(year: int, month: int) =
        DateOnly(year, month, 1).AddMonths(1).AddDays(-1)
