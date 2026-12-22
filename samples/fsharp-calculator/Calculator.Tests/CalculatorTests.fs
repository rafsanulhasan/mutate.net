module FsCalculator.Tests.CalculatorTests

open System
open Xunit
open FsCalculator

[<Fact>]
let ``add adds`` () = Assert.Equal(5, Calculator.add 2 3)

[<Fact>]
let ``subtract subtracts`` () = Assert.Equal(-1, Calculator.subtract 2 3)

[<Fact>]
let ``multiply multiplies`` () = Assert.Equal(6, Calculator.multiply 2 3)

[<Fact>]
let ``divide divides`` () = Assert.Equal(2, Calculator.divide 7 3)

[<Fact>]
let ``divide by zero throws`` () =
    Assert.Throws<ArgumentException>(fun () -> Calculator.divide 1 0 |> ignore) |> ignore

[<Fact>]
let ``isPositive`` () =
    Assert.True(Calculator.isPositive 3)
    Assert.False(Calculator.isPositive -3)

[<Fact>]
let ``clamp keeps values in range`` () =
    Assert.Equal(1, Calculator.clamp 1 10 -5)
    Assert.Equal(10, Calculator.clamp 1 10 50)
    Assert.Equal(5, Calculator.clamp 1 10 5)

[<Fact>]
let ``sign`` () =
    Assert.Equal(1, Calculator.sign 7)
    Assert.Equal(-1, Calculator.sign -7)

[<Fact>]
let ``negate`` () = Assert.Equal(-4, Calculator.negate 4)

[<Fact>]
let ``isEven`` () =
    Assert.True(Calculator.isEven 4)
    Assert.False(Calculator.isEven 3)

[<Fact>]
let ``bothPositive`` () = Assert.True(Calculator.bothPositive 1 2)

[<Fact>]
let ``isNotEmpty`` () = Assert.True(Calculator.isNotEmpty "x")
