/// Figures over a list of values.
module Calculator.Statistics

let private requireValues (values: float list) =
    if values.IsEmpty then
        raise (CalculatorException "at least one value is needed")

let sum (values: float list) = List.sum values

let mean values =
    requireValues values
    sum values / float values.Length

let median values =
    requireValues values
    let sorted = values |> List.sort |> Array.ofList
    let middle = sorted.Length / 2

    if sorted.Length % 2 = 1 then
        sorted[middle]
    else
        (sorted[middle - 1] + sorted[middle]) / 2.0

/// The variance of a whole population.
let variance values =
    let mean = mean values
    let total = values |> List.sumBy (fun value -> (value - mean) * (value - mean))
    total / float values.Length

let standardDeviation values = sqrt (variance values)

let smallest values =
    requireValues values

    values
    |> List.reduce (fun smallest value -> if value < smallest then value else smallest)

let largest values =
    requireValues values

    values
    |> List.reduce (fun largest value -> if value > largest then value else largest)
