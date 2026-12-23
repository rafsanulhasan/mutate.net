module Bank.Application.UnitTests.CarLoan.CarLoanValidatorTests

open System
open Bank.Application
open Bank.Application.CarLoan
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
    Assert.Empty(CarLoanValidator.validate (request 2000m 36 "EUR"))

[<Theory>]
[<InlineData("0", 36, "EUR", "amount.positive")>]
[<InlineData("120001", 36, "EUR", "amount.max")>]
[<InlineData("100", 85, "EUR", "term.range")>]
[<InlineData("100", 36, "XYZ", "currency.unsupported")>]
let ``A broken rule is reported by code`` (amount: string) term currency code =
    let error =
        Assert.Single(CarLoanValidator.validate (request (decimal amount) term currency))

    Assert.Equal(code, error.Code)

[<Fact>]
let ``Missing customer and long purpose are both reported`` () =
    let errors =
        CarLoanValidator.validate
            { request 2000m 36 "EUR" with
                CustomerId = Guid.Empty
                Purpose = Some(String('x', 201))
            }

    Assert.Equal<string list>([ "customer.required"; "purpose.length" ], errors |> List.map _.Code)
