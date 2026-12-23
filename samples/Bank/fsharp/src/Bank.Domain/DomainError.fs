namespace Bank.Domain

/// A validation or business error, by code.
type DomainError = { Code: string; Message: string }

[<RequireQualifiedAccess>]
module DomainError =
    let create code message = { Code = code; Message = message }

    let notFound what =
        create $"{what}.notFound" $"{what} was not found."

/// The outcome of an operation that can fail on business rules.
type Outcome<'T> = Result<'T, DomainError list>

[<RequireQualifiedAccess>]
module Outcome =
    let fail code message : Outcome<'T> =
        Error [ DomainError.create code message ]

    let notFound what : Outcome<'T> = Error [ DomainError.notFound what ]

    let hasError code (outcome: Outcome<'T>) =
        match outcome with
        | Ok _ -> false
        | Error errors -> errors |> List.exists (fun error -> error.Code = code)
