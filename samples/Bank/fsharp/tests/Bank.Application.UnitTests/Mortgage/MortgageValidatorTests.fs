module Bank.Application.UnitTests.Mortgage.MortgageValidatorTests

open System
open Bank.Application
open Bank.Application.Mortgage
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
    Assert.Empty(MortgageValidator.validate (request 2000m 60 "EUR"))

[<Theory>]
[<InlineData("0", 60, "EUR", "amount.positive")>]
[<InlineData("1500001", 60, "EUR", "amount.max")>]
[<InlineData("100", 361, "EUR", "term.range")>]
[<InlineData("100", 60, "XYZ", "currency.unsupported")>]
let ``A broken rule is reported by code`` (amount: string) term currency code =
    let error =
        Assert.Single(MortgageValidator.validate (request (decimal amount) term currency))

    Assert.Equal(code, error.Code)

[<Fact>]
let ``Missing customer and long purpose are both reported`` () =
    let errors =
        MortgageValidator.validate
            { request 2000m 60 "EUR" with
                CustomerId = Guid.Empty
                Purpose = Some(String('x', 201))
            }

    Assert.Equal<string list>([ "customer.required"; "purpose.length" ], errors |> List.map _.Code)
