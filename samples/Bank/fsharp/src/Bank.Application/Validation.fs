namespace Bank.Application

open System
open Bank.Domain

[<RequireQualifiedAccess>]
module Validation =
    /// A rule over a request; a broken rule is an error with a code.
    let rule code message holds =
        if holds then
            None
        else
            Some(DomainError.create code message)

    /// The errors of all broken rules, in order.
    let errors (rules: DomainError option list) = List.choose id rules

/// A request for a product.
type ProductRequest =
    {
        CustomerId: Guid
        Amount: decimal
        TermMonths: int
        Currency: string
        Purpose: string option
    }

/// Signals a scoring product weighs.
type RiskSignals =
    {
        Amount: decimal
        CountryMismatch: bool
        NewDevice: bool
        RecentAttempts: int
        AccountAgeDays: int
    }

[<RequireQualifiedAccess>]
type Decision =
    | Approve
    | Review
    | Block
