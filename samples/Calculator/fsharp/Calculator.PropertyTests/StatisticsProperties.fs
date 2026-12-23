module Calculator.PropertyTests.StatisticsProperties

open Calculator
open FsCheck
open FsCheck.FSharp
open FsCheck.Xunit

/// Whole numbers keep the sums exact.
let private asValues (NonEmptyArray(numbers: int16 array)) =
    numbers |> Array.map float |> List.ofArray

[<Property>]
let ``Sums of parts add up to the sum of the whole`` (left: int16 list) (right: int16 list) =
    let left, right = List.map float left, List.map float right
    Statistics.sum (left @ right) = Statistics.sum left + Statistics.sum right

[<Property>]
let ``Deviations from the mean cancel out`` numbers =
    let values = asValues numbers
    let mean = Statistics.mean values
    abs (values |> List.sumBy (fun value -> value - mean)) < 1e-6

[<Property>]
let ``The ends are values and all others lie between them`` numbers =
    let values = asValues numbers
    let smallest, largest = Statistics.smallest values, Statistics.largest values

    List.contains smallest values
    && List.contains largest values
    && values |> List.forall (fun value -> smallest <= value && value <= largest)

[<Property>]
let ``As many values lie below the median as above it`` numbers =
    let values = asValues numbers
    let median = Statistics.median values
    let atMost = values |> List.filter (fun value -> value <= median) |> List.length
    let atLeast = values |> List.filter (fun value -> value >= median) |> List.length
    2 * atMost >= values.Length && 2 * atLeast >= values.Length

[<Property>]
let ``The order of the values does not matter`` numbers =
    let values = asValues numbers

    Prop.forAll (values |> Gen.shuffle |> Gen.map List.ofArray |> Arb.fromGen) (fun shuffled ->
        Statistics.median shuffled = Statistics.median values
        && Statistics.smallest shuffled = Statistics.smallest values
        && Statistics.largest shuffled = Statistics.largest values)

[<Property>]
let ``Moving all values moves the mean and keeps the spread`` numbers (distance: int16) =
    let values = asValues numbers
    let moved = values |> List.map (fun value -> value + float distance)

    abs (Statistics.mean moved - Statistics.mean values - float distance) < 1e-6
    && abs (Statistics.standardDeviation moved - Statistics.standardDeviation values) < 1e-6

[<Property>]
let ``Stretching all values stretches the spread`` numbers =
    let values = asValues numbers
    let doubled = values |> List.map (fun value -> value * -2.0)
    let spread = Statistics.standardDeviation values

    spread >= 0.0
    && abs (Statistics.standardDeviation doubled - 2.0 * spread) < 1e-6
