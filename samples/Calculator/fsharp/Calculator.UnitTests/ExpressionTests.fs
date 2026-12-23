/// The parser and the functions, without a session around them.
module Calculator.UnitTests.ExpressionTests

open System
open Calculator
open Xunit

let private evaluate expression =
    let constants = Map [ "pi", Math.PI; "e", Math.E ]
    Parser(Tokenizer.tokenize expression, constants).Evaluate()

[<Theory>]
[<InlineData("1 + 2", 3.0)>]
[<InlineData("7 - 2 - 1", 4.0)>]
[<InlineData("2 + 3 * 4", 14.0)>]
[<InlineData("(2 + 3) * 4", 20.0)>]
[<InlineData("12 / 4 / 3", 1.0)>]
[<InlineData("7 % 4", 3.0)>]
[<InlineData("-7 % 4", 1.0)>]
[<InlineData("-3 + 5", 2.0)>]
[<InlineData("+3", 3.0)>]
[<InlineData("--3", 3.0)>]
[<InlineData("2 ^ 3 ^ 2", 512.0)>]
[<InlineData("-2 ^ 2", -4.0)>]
[<InlineData("2 ^ -1", 0.5)>]
[<InlineData("3! + 1", 7.0)>]
[<InlineData("3!!", 720.0)>]
[<InlineData("2 * pi", 6.283185307179586)>]
let ``Evaluates`` expression (expected: float) =
    Assert.Equal(expected, evaluate expression, 12)

[<Theory>]
[<InlineData("sqrt(16)", 4.0)>]
[<InlineData("abs(-3)", 3.0)>]
[<InlineData("sin(0)", 0.0)>]
[<InlineData("cos(0)", 1.0)>]
[<InlineData("tan(0)", 0.0)>]
[<InlineData("sin(1)", 0.8414709848078965)>]
[<InlineData("tan(1)", 1.5574077246549023)>]
[<InlineData("ln(e)", 1.0)>]
[<InlineData("log(1000)", 3.0)>]
[<InlineData("log(8, 2)", 3.0)>]
[<InlineData("round(2.5)", 3.0)>]
[<InlineData("round(2.345, 1)", 2.3)>]
[<InlineData("gcd(12, 18)", 6.0)>]
[<InlineData("lcm(4, 6)", 12.0)>]
[<InlineData("sum()", 0.0)>]
[<InlineData("sum(1, 2, 3)", 6.0)>]
[<InlineData("mean(1, 2, 6)", 3.0)>]
[<InlineData("median(5, 1, 3)", 3.0)>]
[<InlineData("stdev(2, 4, 4, 4, 5, 5, 7, 9)", 2.0)>]
[<InlineData("min(3, 1, 2)", 1.0)>]
[<InlineData("max(1, 3, 2)", 3.0)>]
let ``Calls functions`` expression (expected: float) =
    Assert.Equal(expected, evaluate expression, 12)

[<Theory>]
[<InlineData("", "the expression is not complete")>]
[<InlineData("1 +", "the expression is not complete")>]
[<InlineData("1 2", "unexpected '2' at 2")>]
[<InlineData("* 2", "unexpected '*' at 0")>]
[<InlineData("(1 + 2", "expected ')' at 6")>]
[<InlineData("sum(1, 2", "expected ')' at 8")>]
[<InlineData("nope", "unknown name 'nope'")>]
[<InlineData("nope(1)", "unknown function 'nope'")>]
[<InlineData("sqrt(1, 2)", "wrong number of arguments for 'sqrt'")>]
[<InlineData("sqrt()", "wrong number of arguments for 'sqrt'")>]
[<InlineData("log(1, 2, 3)", "wrong number of arguments for 'log'")>]
[<InlineData("gcd(1)", "wrong number of arguments for 'gcd'")>]
[<InlineData("1 / 0", "cannot divide by zero")>]
[<InlineData("1 % 0", "cannot divide by zero")>]
let ``Explains what is wrong`` expression message =
    let error =
        Assert.Throws<CalculatorException>(fun () -> evaluate expression |> ignore)

    Assert.Equal(message, error.Message)
