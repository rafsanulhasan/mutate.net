module Calculator.UnitTests.NumberBasesTests

open Calculator
open Xunit

[<Theory>]
[<InlineData(10L, 2, "1010")>]
[<InlineData(255L, 16, "FF")>]
[<InlineData(-255L, 16, "-FF")>]
[<InlineData(35L, 36, "Z")>]
[<InlineData(0L, 2, "0")>]
let ``Formats and parses`` (value: int64) numberBase text =
    Assert.Equal(text, NumberBases.format value numberBase)
    Assert.Equal(value, NumberBases.parse text numberBase)

[<Fact>]
let ``Parses lower case`` () =
    Assert.Equal(255L, NumberBases.parse "ff" 16)

[<Theory>]
[<InlineData("", 10, "a number needs digits")>]
[<InlineData("-", 10, "a number needs digits")>]
[<InlineData("12", 2, "'2' is not a digit in base 2")>]
[<InlineData("1?", 10, "'?' is not a digit in base 10")>]
[<InlineData("1", 1, "the base must be 2 to 36")>]
[<InlineData("1", 37, "the base must be 2 to 36")>]
let ``Rejects other text`` text numberBase message =
    let error =
        Assert.Throws<CalculatorException>(fun () -> NumberBases.parse text numberBase |> ignore)

    Assert.Equal(message, error.Message)

[<Fact>]
let ``Formats in base 2 to 36 only`` () =
    for numberBase in [ 1; 37 ] do
        Assert.Throws<CalculatorException>(fun () -> NumberBases.format 1L numberBase |> ignore)
        |> ignore
