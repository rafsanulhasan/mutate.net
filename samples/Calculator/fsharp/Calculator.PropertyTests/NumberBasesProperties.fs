module Calculator.PropertyTests.NumberBasesProperties

open System
open Calculator
open FsCheck
open FsCheck.FSharp
open FsCheck.Xunit

let private bases = Gen.choose (2, 36) |> Arb.fromGen

[<Property>]
let ``Parsing undoes formatting in every base`` (DoNotSize(value: int64)) =
    value <> Int64.MinValue
    ==> Prop.forAll bases (fun numberBase ->
        let text = NumberBases.format value numberBase

        NumberBases.parse text numberBase = value
        && NumberBases.parse (text.ToLowerInvariant()) numberBase = value)

[<Property>]
let ``Formatting agrees with the framework`` (value: int) =
    let text = NumberBases.format (int64 value) 10
    text = string value

[<Property>]
let ``A number times its base gets a zero at the end`` (value: int) =
    value <> 0
    ==> Prop.forAll bases (fun numberBase ->
        let shifted = int64 value * int64 numberBase
        NumberBases.format shifted numberBase = NumberBases.format (int64 value) numberBase + "0")

[<Property>]
let ``The base itself is no digit`` () =
    Prop.forAll (Gen.choose (2, 35) |> Arb.fromGen) (fun numberBase ->
        let digit = NumberBases.format (int64 numberBase) 36

        try
            NumberBases.parse digit numberBase |> ignore
            false
        with :? CalculatorException as error ->
            error.Message = $"'{digit}' is not a digit in base {numberBase}")
