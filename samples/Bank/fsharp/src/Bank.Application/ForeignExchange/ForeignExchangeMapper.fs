namespace Bank.Application.ForeignExchange

open System.Globalization
open Bank.Application

type ForeignExchangeView =
    {
        Reference: string
        Amount: string
        Rate: string
        Tier: string
        Term: string
        Status: string
    }

module ForeignExchangeMapper =
    let private termOf months =
        match months with
        | 0 -> "open-ended"
        | 1 -> "1 month"
        | _ when months < 12 -> $"{months} months"
        | _ when months % 12 = 0 -> $"{months / 12} years"
        | _ -> $"{months / 12} years {months % 12} months"

    let private statusOf (contract: ProductContract) today =
        if contract.IsActiveOn today then "active"
        elif today < contract.StartsOn then "pending"
        else "ended"

    let toView today (contract: ProductContract) =
        let id = contract.Id.ToString("N").Substring(0, 8).ToUpperInvariant()

        {
            Reference = $"FOR15-{id}"
            Amount = contract.Amount.ToString("N2", CultureInfo.InvariantCulture)
            Rate = contract.Rate.ToString("P2", CultureInfo.InvariantCulture)
            Tier = (string contract.Tier).ToLowerInvariant()
            Term = termOf contract.TermMonths
            Status = statusOf contract today
        }

    /// The largest contracts first, and the oldest first among equals.
    let toViews today (contracts: ProductContract list) =
        contracts
        |> List.sortBy _.StartsOn
        |> List.sortByDescending _.Amount
        |> List.map (toView today)
