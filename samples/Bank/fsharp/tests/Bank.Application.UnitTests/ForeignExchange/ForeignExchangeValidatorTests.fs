module Bank.Application.UnitTests.ForeignExchange.ForeignExchangeValidatorTests

open System
open Bank.Application
open Bank.Application.ForeignExchange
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
    Assert.Empty(ForeignExchangeValidator.validate (request 500m 0 "EUR"))

[<Theory>]
[<InlineData("0", 0, "EUR", "amount.positive")>]
[<InlineData("1000001", 0, "EUR", "amount.max")>]
[<InlineData("100", 1, "EUR", "term.range")>]
[<InlineData("100", 0, "XYZ", "currency.unsupported")>]
let ``A broken rule is reported by code`` (amount: string) term currency code =
    let error =
        Assert.Single(ForeignExchangeValidator.validate (request (decimal amount) term currency))

    Assert.Equal(code, error.Code)

[<Fact>]
let ``Missing customer and long purpose are both reported`` () =
    let errors =
        ForeignExchangeValidator.validate
            { request 500m 0 "EUR" with
                CustomerId = Guid.Empty
                Purpose = Some(String('x', 201))
            }

    Assert.Equal<string list>([ "customer.required"; "purpose.length" ], errors |> List.map _.Code)
