module Bank.Application.UnitTests.TermDeposit.TermDepositValidatorTests

open System
open Bank.Application
open Bank.Application.TermDeposit
open Xunit

let private request amount term currency =
    {
        CustomerId = Guid.NewGuid()
        Amount = amount
        TermMonths = term
        Currency = currency
        Purpose = None
    }

[<Fact>]
let ``A complete request is valid`` () =
    Assert.Empty(TermDepositValidator.validate (request 2000m 12 "EUR"))

[<Theory>]
[<InlineData("0", 12, "EUR", "amount.positive")>]
[<InlineData("2000001", 12, "EUR", "amount.max")>]
[<InlineData("100", 121, "EUR", "term.range")>]
[<InlineData("100", 12, "XYZ", "currency.unsupported")>]
let ``A broken rule is reported by code`` (amount: string) term currency code =
    let error =
        Assert.Single(TermDepositValidator.validate (request (decimal amount) term currency))

    Assert.Equal(code, error.Code)

[<Fact>]
let ``Missing customer and long purpose are both reported`` () =
    let errors =
        TermDepositValidator.validate
            { request 2000m 12 "EUR" with
                CustomerId = Guid.Empty
                Purpose = Some(String('x', 201))
            }

    Assert.Equal<string list>([ "customer.required"; "purpose.length" ], errors |> List.map _.Code)
