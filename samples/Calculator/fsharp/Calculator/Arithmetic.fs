/// The operations behind the keys.
module Calculator.Arithmetic

open System

/// 170! is the largest factorial a float holds.
[<Literal>]
let LargestFactorial = 170

let divide left right =
    if right = 0.0 then
        raise (CalculatorException "cannot divide by zero")

    left / right

/// The remainder, with the sign of the divisor.
let modulo left right =
    if right = 0.0 then
        raise (CalculatorException "cannot divide by zero")

    left - right * floor (left / right)

let power value exponent =
    if value = 0.0 && exponent < 0.0 then
        raise (CalculatorException "cannot divide by zero")

    let result = value ** exponent

    if Double.IsNaN result then
        raise (CalculatorException "the power is not a real number")

    result

let squareRoot value =
    if value < 0.0 then
        raise (CalculatorException "the root of a negative number is not real")

    sqrt value

let logarithm value numberBase =
    if value <= 0.0 || numberBase <= 0.0 || numberBase = 1.0 then
        raise (CalculatorException "the logarithm is not defined")

    log value / log numberBase

let factorial value =
    if value < 0.0 || value <> floor value || value > float LargestFactorial then
        raise (CalculatorException $"the factorial needs a whole number from 0 to {LargestFactorial}")

    Seq.fold (fun product factor -> product * float factor) 1.0 (seq { 2 .. int value })

let greatestCommonDivisor (left: int64) (right: int64) =
    let rec reduce a b = if b = 0L then a else reduce b (a % b)
    reduce (abs left) (abs right)

let leastCommonMultiple left right =
    if left = 0L || right = 0L then
        0L
    else
        abs (left / greatestCommonDivisor left right * right)

/// Rounds half away from zero.
let round value digits =
    if digits < 0 || digits > 15 then
        raise (CalculatorException "round to 0 to 15 digits")

    let scale = 10.0 ** float digits
    let shifted = floor (abs value * scale + 0.5) / scale
    if value < 0.0 then -shifted else shifted

let isPrime value =
    let rec hasNoDivisorFrom divisor =
        divisor * divisor > value
        || (value % divisor <> 0L && hasNoDivisorFrom (divisor + 1L))

    value >= 2L && hasNoDivisorFrom 2L
