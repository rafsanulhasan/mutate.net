module Calculator.UnitTests.TokenizerTests

open Calculator
open Xunit

[<Theory>]
[<InlineData("7", 7.0)>]
[<InlineData("12.5", 12.5)>]
[<InlineData(".5", 0.5)>]
[<InlineData("2e3", 2000.0)>]
[<InlineData("25e-1", 2.5)>]
[<InlineData("1e+2", 100.0)>]
[<InlineData("90", 90.0)>]
let ``Reads a number`` (text: string) (value: float) =
    let expected =
        [
            {
                Kind = TokenKind.Number
                Text = text
                Value = value
                Position = 0
            }
            {
                Kind = TokenKind.End
                Text = ""
                Value = 0.0
                Position = text.Length
            }
        ]

    Assert.Equal<Token list>(expected, Tokenizer.tokenize text)

[<Fact>]
let ``Splits names numbers and symbols`` () =
    let tokens = Tokenizer.tokenize "x_1 +\t2*Zz(a9)"

    Assert.Equal<string list>([ "x_1"; "+"; "2"; "*"; "Zz"; "("; "a9"; ")"; "" ], tokens |> List.map _.Text)
    Assert.Equal<int list>([ 0; 4; 6; 7; 8; 10; 11; 13; 14 ], tokens |> List.map _.Position)
    Assert.Equal(TokenKind.Name, tokens[0].Kind)
    Assert.Equal(TokenKind.Symbol, tokens[1].Kind)

[<Fact>]
let ``An e without digits is a name`` () =
    Assert.Equal<string list>([ "2"; "e"; "" ], Tokenizer.tokenize "2e" |> List.map _.Text)
    Assert.Equal<string list>([ "2"; "e"; "+"; "" ], Tokenizer.tokenize "2e+" |> List.map _.Text)

[<Theory>]
[<InlineData("1.2.3", "'1.2.3' is not a number")>]
[<InlineData(".", "'.' is not a number")>]
[<InlineData("1 # 2", "unexpected '#' at 2")>]
let ``Rejects what it does not know`` text message =
    let error =
        Assert.Throws<CalculatorException>(fun () -> Tokenizer.tokenize text |> ignore)

    Assert.Equal(message, error.Message)
