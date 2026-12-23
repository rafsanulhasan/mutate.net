/// The functions an expression can call, by name.
module Calculator.Functions

open System

let private wrongCount name =
    raise (CalculatorException $"wrong number of arguments for '{name}'")

let private single name arguments =
    match arguments with
    | [ value ] -> value
    | _ -> wrongCount name

let private wholePair name arguments =
    match arguments with
    | [ left; right ] -> int64 left, int64 right
    | _ -> wrongCount name

let call name (arguments: float list) =
    match name with
    | "sqrt" -> Arithmetic.squareRoot (single name arguments)
    | "abs" -> abs (single name arguments)
    | "sin" -> sin (single name arguments)
    | "cos" -> cos (single name arguments)
    | "tan" -> tan (single name arguments)
    | "ln" -> Arithmetic.logarithm (single name arguments) Math.E
    | "log" ->
        match arguments with
        | [ value ] -> Arithmetic.logarithm value 10.0
        | [ value; numberBase ] -> Arithmetic.logarithm value numberBase
        | _ -> wrongCount name
    | "round" ->
        match arguments with
        | [ value ] -> Arithmetic.round value 0
        | [ value; digits ] -> Arithmetic.round value (int digits)
        | _ -> wrongCount name
    | "gcd" -> wholePair name arguments ||> Arithmetic.greatestCommonDivisor |> float
    | "lcm" -> wholePair name arguments ||> Arithmetic.leastCommonMultiple |> float
    | "sum" -> Statistics.sum arguments
    | "mean" -> Statistics.mean arguments
    | "median" -> Statistics.median arguments
    | "stdev" -> Statistics.standardDeviation arguments
    | "min" -> Statistics.smallest arguments
    | "max" -> Statistics.largest arguments
    | _ -> raise (CalculatorException $"unknown function '{name}'")
