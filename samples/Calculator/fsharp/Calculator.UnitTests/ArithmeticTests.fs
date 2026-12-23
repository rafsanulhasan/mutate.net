module Calculator.UnitTests.ArithmeticTests

open System
open Calculator
open Xunit

[<Fact>]
let ``Divides`` () =
    Assert.Equal(2.5, Arithmetic.divide 5.0 2.0)

    let error =
        Assert.Throws<CalculatorException>(fun () -> Arithmetic.divide 5.0 0.0 |> ignore)

    Assert.Equal("cannot divide by zero", error.Message)

[<Fact>]
let ``The remainder has the sign of the divisor`` () =
    Assert.Equal(1.0, Arithmetic.modulo 7.0 3.0)
    Assert.Equal(-2.0, Arithmetic.modulo 7.0 -3.0)

    Assert.Throws<CalculatorException>(fun () -> Arithmetic.modulo 7.0 0.0 |> ignore)
    |> ignore

[<Fact>]
let ``Raises to a power`` () =
    Assert.Equal(1024.0, Arithmetic.power 2.0 10.0)
    Assert.Equal(0.0, Arithmetic.power 0.0 2.0)
    Assert.Equal(1.0, Arithmetic.power 0.0 0.0)

    let zero =
        Assert.Throws<CalculatorException>(fun () -> Arithmetic.power 0.0 -1.0 |> ignore)

    Assert.Equal("cannot divide by zero", zero.Message)

    let negative =
        Assert.Throws<CalculatorException>(fun () -> Arithmetic.power -8.0 0.5 |> ignore)

    Assert.Equal("the power is not a real number", negative.Message)

[<Fact>]
let ``Takes roots`` () =
    Assert.Equal(3.0, Arithmetic.squareRoot 9.0)
    Assert.Equal(0.0, Arithmetic.squareRoot 0.0)

    Assert.Throws<CalculatorException>(fun () -> Arithmetic.squareRoot -1.0 |> ignore)
    |> ignore

[<Fact>]
let ``Takes logarithms`` () =
    Assert.Equal(5.0, Arithmetic.logarithm 32.0 2.0, 12)
    Assert.Equal(-1.0, Arithmetic.logarithm 2.0 0.5, 12)

[<Theory>]
[<InlineData(0.0, 10.0)>]
[<InlineData(-1.0, 10.0)>]
[<InlineData(5.0, 0.0)>]
[<InlineData(5.0, -2.0)>]
[<InlineData(5.0, 1.0)>]
let ``Some logarithms are not defined`` value numberBase =
    Assert.Throws<CalculatorException>(fun () -> Arithmetic.logarithm value numberBase |> ignore)
    |> ignore

[<Theory>]
[<InlineData(0.0, 1.0)>]
[<InlineData(1.0, 1.0)>]
[<InlineData(5.0, 120.0)>]
[<InlineData(10.0, 3628800.0)>]
let ``Takes factorials`` (value: float) (expected: float) =
    Assert.Equal(expected, Arithmetic.factorial value)

[<Fact>]
let ``The factorial needs a whole number in range`` () =
    Assert.True(Double.IsFinite(Arithmetic.factorial 170.0))

    for value in [ 171.0; -1.0; 2.5 ] do
        Assert.Throws<CalculatorException>(fun () -> Arithmetic.factorial value |> ignore)
        |> ignore

[<Theory>]
[<InlineData(12L, 18L, 6L)>]
[<InlineData(-12L, 18L, 6L)>]
[<InlineData(17L, 5L, 1L)>]
[<InlineData(0L, 4L, 4L)>]
[<InlineData(4L, 0L, 4L)>]
let ``Finds the greatest common divisor`` (left: int64) (right: int64) (expected: int64) =
    Assert.Equal(expected, Arithmetic.greatestCommonDivisor left right)

[<Theory>]
[<InlineData(4L, 6L, 12L)>]
[<InlineData(-4L, 6L, 12L)>]
[<InlineData(0L, 6L, 0L)>]
[<InlineData(6L, 0L, 0L)>]
let ``Finds the least common multiple`` (left: int64) (right: int64) (expected: int64) =
    Assert.Equal(expected, Arithmetic.leastCommonMultiple left right)

[<Theory>]
[<InlineData(2.5, 0, 3.0)>]
[<InlineData(-2.5, 0, -3.0)>]
[<InlineData(2.4, 0, 2.0)>]
[<InlineData(1.25, 1, 1.3)>]
[<InlineData(1234.5678, 2, 1234.57)>]
[<InlineData(0.0, 3, 0.0)>]
let ``Rounds half away from zero`` (value: float) (digits: int) (expected: float) =
    Assert.Equal(expected, Arithmetic.round value digits, 12)

[<Fact>]
let ``Rounds to 0 to 15 digits`` () =
    Assert.Equal(1.0, Arithmetic.round 1.0 15)

    for digits in [ -1; 16 ] do
        Assert.Throws<CalculatorException>(fun () -> Arithmetic.round 1.0 digits |> ignore)
        |> ignore

[<Theory>]
[<InlineData(-3L, false)>]
[<InlineData(1L, false)>]
[<InlineData(2L, true)>]
[<InlineData(3L, true)>]
[<InlineData(4L, false)>]
[<InlineData(9L, false)>]
[<InlineData(97L, true)>]
let ``Knows primes`` (value: int64) (expected: bool) =
    Assert.Equal(expected, Arithmetic.isPrime value)
