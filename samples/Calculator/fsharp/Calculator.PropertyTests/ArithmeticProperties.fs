module Calculator.PropertyTests.ArithmeticProperties

open Calculator
open FsCheck.FSharp
open FsCheck.Xunit

[<Property>]
let ``The greatest common divisor divides both and leaves nothing in common`` (left: int) (right: int) =
    (left <> 0 || right <> 0)
    ==> lazy
        (let left, right = int64 left, int64 right
         let divisor = Arithmetic.greatestCommonDivisor left right

         divisor > 0L
         && left % divisor = 0L
         && right % divisor = 0L
         && Arithmetic.greatestCommonDivisor (left / divisor) (right / divisor) = 1L)

[<Property>]
let ``The greatest common divisor times the least common multiple is the product`` (left: int) (right: int) =
    let left, right = int64 left, int64 right

    let product =
        Arithmetic.greatestCommonDivisor left right
        * Arithmetic.leastCommonMultiple left right

    product = abs (left * right)

[<Property>]
let ``One changes nothing in a least common multiple and the order does not matter`` (left: int) (right: int) =
    let left, right = int64 left, int64 right

    Arithmetic.leastCommonMultiple left 1L = abs left
    && Arithmetic.leastCommonMultiple left right = Arithmetic.leastCommonMultiple right left

[<Property>]
let ``A division leaves a remainder between zero and the divisor`` (left: int) (right: int) =
    right <> 0
    ==> lazy
        (let left, right = float left, float right
         let rest = Arithmetic.modulo left right
         let quotient = Arithmetic.divide (left - rest) right
         abs rest < abs right && rest * right >= 0.0 && quotient = floor quotient)

[<Property>]
let ``A root squared is the value`` (value: uint16) =
    let root = Arithmetic.squareRoot (float value)
    root >= 0.0 && abs (Arithmetic.power root 2.0 - float value) < 1e-9

[<Property>]
let ``A logarithm undoes a power`` () =
    let cases = Gen.zip (Gen.choose (2, 20)) (Gen.choose (-10, 10)) |> Arb.fromGen

    Prop.forAll cases (fun (numberBase, exponent) ->
        let power = Arithmetic.power (float numberBase) (float exponent)
        abs (Arithmetic.logarithm power (float numberBase) - float exponent) < 1e-9)

[<Property>]
let ``Each factorial is the one before times its number`` () =
    Prop.forAll (Gen.choose (1, 170) |> Arb.fromGen) (fun number ->
        let number = float number
        Arithmetic.factorial number = Arithmetic.factorial (number - 1.0) * number)

[<Property>]
let ``Rounding moves a value by half a unit at most and only once`` (thousandths: int) =
    Prop.forAll (Gen.choose (0, 3) |> Arb.fromGen) (fun digits ->
        let value = float thousandths / 1000.0
        let rounded = Arithmetic.round value digits

        abs (rounded - value) <= 0.5 * 10.0 ** -(float digits) + 1e-6
        && Arithmetic.round rounded digits = rounded
        && Arithmetic.round -value digits = -rounded)

[<Property>]
let ``A product is not prime and what is not prime has a divisor`` () =
    let factor = Gen.choose (2, 200) |> Gen.map int64

    Prop.forAll (Gen.zip factor factor |> Arb.fromGen) (fun (left, right) ->
        let hasDivisor =
            Seq.exists (fun divisor -> left % divisor = 0L) (seq { 2L .. left - 1L })

        not (Arithmetic.isPrime (left * right)) && Arithmetic.isPrime left <> hasDivisor)
