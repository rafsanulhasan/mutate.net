module Bank.PropertyTests.MoneyProperties

open Bank.Application
open Bank.Domain
open Bank.Infrastructure
open FsCheck.FSharp
open FsCheck.Xunit

let private currencies = Gen.elements Currencies.all

let private euro (cents: int) =
    {
        Amount = decimal cents / 100m
        Currency = "EUR"
    }

[<Property>]
let ``Subtracting undoes adding`` (a: int) (b: int) =
    let a, b = euro a, euro b
    a + b = b + a && a + b - b = a && (a - a).IsZero

[<Property>]
let ``The order of amounts is the sign of their difference`` (a: int) (b: int) =
    let a, b = euro a, euro b
    (a < b) = (a - b).IsNegative && (a <= b) = not (a > b) && (a >= b) = (b <= a)

[<Property>]
let ``Amounts in different currencies never combine`` (amount: int) =
    let pairs =
        Gen.zip currencies currencies |> Gen.where (fun (left, right) -> left <> right)

    let isRefused combine =
        try
            combine () |> ignore
            false
        with :? CurrencyMismatchException ->
            true

    Prop.forAll (Arb.fromGen pairs) (fun (left, right) ->
        let left = { euro amount with Currency = left }
        let right = { euro amount with Currency = right }

        left <> right
        && isRefused (fun () -> left + right)
        && isRefused (fun () -> left - right)
        && isRefused (fun () -> max left right))

[<Property>]
let ``Rounding moves an amount by half a unit at most and only once`` (thousandths: int) =
    Prop.forAll (Arb.fromGen currencies) (fun currency ->
        let money =
            {
                Amount = decimal thousandths / 1000m
                Currency = currency
            }

        let rounded = money.Round()
        let unit = if Currencies.decimalPlaces currency = 0 then 1m else 0.01m

        abs (rounded.Amount - money.Amount) <= unit / 2m
        && rounded.Amount % unit = 0m
        && rounded.Round() = rounded
        && (-money).Round() = -rounded)

[<Property>]
let ``Multiplying spreads over a sum`` (a: int) (b: int) (factor: int16) =
    let a, b, factor = euro a, euro b, decimal factor
    (a + b) * factor = a * factor + b * factor

[<Property>]
let ``The absolute amount ignores the sign`` (cents: int) =
    let money = euro cents
    abs money = abs -money && not (abs money).IsNegative

/// Rates have six decimals, so a small rate is only exact to about one in ten thousand.
let private isClose (left: decimal) (right: decimal) = abs (left / right - 1m) < 0.0003m

[<Property>]
let ``Converting there and back or by way of a third currency costs nothing`` () =
    let rates: IExchangeRates = StaticExchangeRates()
    let rate source target = rates.Rate(source, target).Value

    Prop.forAll (Gen.zip3 currencies currencies currencies |> Arb.fromGen) (fun (a, b, c) ->
        rate a a = 1m
        && isClose (rate a b * rate b a) 1m
        && isClose (rate a b * rate b c) (rate a c))
