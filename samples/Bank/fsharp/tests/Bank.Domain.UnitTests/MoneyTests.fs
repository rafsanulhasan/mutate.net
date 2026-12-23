module Bank.Domain.UnitTests.MoneyTests

open Bank.Domain
open Xunit

let private money amount currency =
    { Amount = amount; Currency = currency }

let private euro amount = money amount "EUR"

[<Theory>]
[<InlineData("10.25", "4.75", "15.00")>]
[<InlineData("-3", "3", "0")>]
[<InlineData("0.1", "0.2", "0.3")>]
let ``Adding`` (a: string) (b: string) (sum: string) =
    Assert.Equal(euro (decimal sum), euro (decimal a) + euro (decimal b))

[<Fact>]
let ``Currencies do not mix`` () =
    Assert.Throws<CurrencyMismatchException>(fun () -> euro 1m + money 1m "USD" |> ignore)
    |> ignore

    Assert.Throws<CurrencyMismatchException>(fun () -> euro 1m > money 1m "USD" |> ignore)
    |> ignore

[<Fact>]
let ``Comparisons`` () =
    let one = euro 1m
    let two = euro 2m
    Assert.True(two > one)
    Assert.True(one < two)
    Assert.True(one <= euro 1m)
    Assert.True(two >= one)
    Assert.False(one >= two)
    Assert.Equal(euro -1m, one - two)
    Assert.True (one - two).IsNegative
    Assert.Equal(one, abs (one - two))

[<Theory>]
[<InlineData("2.345", "EUR", "2.34")>]
[<InlineData("2.355", "EUR", "2.36")>]
[<InlineData("123.5", "JPY", "124")>]
let ``Rounding follows the currency`` (amount: string) currency (expected: string) =
    Assert.Equal(decimal expected, (money (decimal amount) currency).Round().Amount)

[<Fact>]
let ``Text`` () =
    Assert.Equal("1,234.50 EUR", string (euro 1234.5m))

[<Fact>]
let ``Currency table`` () =
    Assert.True(Currencies.isSupported "CHF")
    Assert.False(Currencies.isSupported "XYZ")
    Assert.Equal(0, Currencies.decimalPlaces "JPY")
    Assert.Equal(2, Currencies.decimalPlaces "XYZ")
    Assert.Equal(6, Currencies.all.Length)
