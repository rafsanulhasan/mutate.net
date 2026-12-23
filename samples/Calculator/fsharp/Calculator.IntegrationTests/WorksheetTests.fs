namespace Calculator.IntegrationTests

open Calculator
open Xunit

/// Whole worksheets typed into one calculator, line by line, the way its user does. They go through the tokenizer, the
/// parser, the functions and the arithmetic together, and check what the user reads when a line is wrong.
type WorksheetTests() =
    let session = CalculatorSession()

    let typeLines lines = lines |> List.map session.Evaluate

    let mistake line =
        Assert.Throws<CalculatorException>(fun () -> session.Evaluate line |> ignore).Message

    [<Fact>]
    member _.``A right triangle``() =
        let results =
            typeLines
                [
                    "a = 3"
                    "b = 4"
                    "c = sqrt(a ^ 2 + b ^ 2)"
                    "round(sin(1) ^ 2 + cos(1) ^ 2, 12)"
                    "cos(1)"
                    "c * +-2"
                ]

        Assert.Equal<float list>([ 3.0; 4.0; 5.0; 1.0; 0.5403023058681398; -10.0 ], results)

    [<Fact>]
    member _.``A loan of 1000 over 3 years``() =
        typeLines
            [
                "rate = 0.069 / 12"
                "growth = (1 + rate) ^ 36"
                "payment = round(1000 * rate * growth / (growth - 1), 2)"
            ]
        |> ignore

        Assert.Equal(30.83, session.Answer)
        session.MemoryAdd()
        Assert.Equal(109.88, session.Evaluate "round(payment * 36 - 1000, 2)")
        Assert.Equal(30.83, session.MemoryRecall())
        Assert.Equal(4, session.History.Length)

    [<Fact>]
    member _.``Circles and growth use the constants``() =
        Assert.Equal<float list>([ 2.0; 12.57; 7.39 ], typeLines [ "A = 2"; "round(pi * A ^ 2, 2)"; "round(e ^ A, 2)" ])

    [<Fact>]
    member _.``Numbers in other bases``() =
        let answer = int64 (session.Evaluate "2 ^ 8 - 1")
        Assert.Equal("11111111", NumberBases.format answer 2)
        Assert.Equal("FF", NumberBases.format answer 16)
        Assert.Equal(session.Answer, float (NumberBases.parse "ff" 16))

    [<Fact>]
    member _.``Whole numbers``() =
        Assert.Equal<float list>(
            [ 0.0; 0.0; 0.0; 7.0; 12.0; 120.0 ],
            typeLines [ "lcm(0, 0)"; "lcm(0, 5)"; "lcm(5, 0)"; "gcd(0, 7)"; "lcm(-4, 6)"; "5!" ]
        )

    [<Theory>]
    [<InlineData("sqrt(-1)", "the root of a negative number is not real")>]
    [<InlineData("ln(0)", "the logarithm is not defined")>]
    [<InlineData("log(2, 1)", "the logarithm is not defined")>]
    [<InlineData("(-1)!", "the factorial needs a whole number from 0 to 170")>]
    [<InlineData("171!", "the factorial needs a whole number from 0 to 170")>]
    [<InlineData("2.5!", "the factorial needs a whole number from 0 to 170")>]
    [<InlineData("(-8) ^ 0.5", "the power is not a real number")>]
    [<InlineData("round(1, 16)", "round to 0 to 15 digits")>]
    [<InlineData("round(1, -1)", "round to 0 to 15 digits")>]
    [<InlineData("round(1, 2, 3)", "wrong number of arguments for 'round'")>]
    [<InlineData("round()", "wrong number of arguments for 'round'")>]
    [<InlineData("log()", "wrong number of arguments for 'log'")>]
    [<InlineData("lcm(1)", "wrong number of arguments for 'lcm'")>]
    [<InlineData("lcm(1, 2, 3)", "wrong number of arguments for 'lcm'")>]
    [<InlineData("gcd(1, 2, 3)", "wrong number of arguments for 'gcd'")>]
    [<InlineData("mean()", "at least one value is needed")>]
    [<InlineData("min()", "at least one value is needed")>]
    [<InlineData("max()", "at least one value is needed")>]
    [<InlineData("median()", "at least one value is needed")>]
    [<InlineData("stdev()", "at least one value is needed")>]
    [<InlineData("1.2.3", "'1.2.3' is not a number")>]
    [<InlineData("2 $ 3", "unexpected '$' at 2")>]
    member _.``A mistake is explained and leaves the worksheet as it was`` (line: string) (message: string) =
        typeLines [ "x = 5" ] |> ignore
        Assert.Equal(message, mistake line)
        mistake ("x = " + line) |> ignore
        Assert.Equal(5.0, session.Answer)
        Assert.Equal(5.0, session.Evaluate "x")
        Assert.Equal<string list>([ "x = 5"; "x" ], session.History |> List.map _.Expression)
