module Bank.Application.UnitTests.Mortgage.MortgageMapperTests

open System
open Bank.Application
open Bank.Application.Mortgage
open Bank.Domain
open Xunit

let private today = DateOnly(2026, 6, 15)

let private contract term startsOn amount =
    {
        Id = Guid.Parse "0123456789abcdef0123456789abcdef"
        CustomerId = Guid.NewGuid()
        AccountId = Guid.NewGuid()
        Product = "MOR8"
        Amount = amount
        TermMonths = term
        Rate = 0.0425m
        Tier = ProductTier.Silver
        StartsOn = startsOn
    }

[<Theory>]
[<InlineData(0, "open-ended")>]
[<InlineData(30, "2 years 6 months")>]
let ``Term is written out`` term expected =
    let view = MortgageMapper.toView today (contract term today 1234.5m)
    Assert.Equal(expected, view.Term)

[<Fact>]
let ``View shows reference amount and status`` () =
    let view = MortgageMapper.toView today (contract 12 (today.AddMonths -13) 1234.5m)
    Assert.Equal("MOR8-01234567", view.Reference)
    Assert.Equal("1,234.50", view.Amount)
    Assert.Equal("silver", view.Tier)
    Assert.Equal("ended", view.Status)

    let pending = MortgageMapper.toView today (contract 12 (today.AddDays 1) 1234.5m)
    Assert.Equal("pending", pending.Status)

    let views =
        MortgageMapper.toViews today [ contract 0 today 1234.5m; contract 0 today 2000m ]

    Assert.Equal<string list>([ "2,000.00"; "1,234.50" ], views |> List.map _.Amount)
