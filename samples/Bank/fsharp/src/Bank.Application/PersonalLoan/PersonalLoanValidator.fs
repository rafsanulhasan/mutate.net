module Bank.Application.PersonalLoan.PersonalLoanValidator

open System
open Bank.Application
open Bank.Domain

let MaxAmount = 75000m

[<Literal>]
let MinTerm = 6

[<Literal>]
let MaxTerm = 96

let validate (request: ProductRequest) =
    Validation.errors
        [
            Validation.rule "customer.required" "A customer is required." (request.CustomerId <> Guid.Empty)
            Validation.rule "amount.positive" "The amount must be positive." (request.Amount > 0m)
            Validation.rule "amount.max" $"The amount may not exceed {MaxAmount}." (request.Amount <= MaxAmount)
            Validation.rule
                "term.range"
                $"The term must be {MinTerm} to {MaxTerm} months."
                (request.TermMonths >= MinTerm && request.TermMonths <= MaxTerm)
            Validation.rule
                "currency.unsupported"
                "The currency is not supported."
                (Currencies.isSupported request.Currency)
            Validation.rule
                "purpose.length"
                "The purpose is too long."
                (request.Purpose |> Option.forall (fun purpose -> purpose.Length <= 200))
        ]
