module Calculator.PropertyTests.TokenizerProperties

open Calculator
open FsCheck.FSharp
open FsCheck.Xunit

let private pieces =
    Gen.elements
        [
            "7"
            "12.5"
            "2e3"
            "4e-2"
            "x"
            "x_1"
            "Zz"
            "sqrt"
            "+"
            "-"
            "*"
            "^"
            "!"
            "("
            ")"
            ","
        ]
    |> Gen.listOf

let private blanks = Gen.elements [ " "; "\t"; " \t " ]

[<Property>]
let ``Pieces between blanks come back as tokens at their positions`` () =
    let lines =
        gen {
            let! pieces = pieces
            let! blanks = Gen.listOfLength pieces.Length blanks
            return pieces, List.map2 (+) pieces blanks |> String.concat ""
        }

    Prop.forAll (Arb.fromGen lines) (fun (pieces, line) ->
        let tokens = Tokenizer.tokenize line

        List.map _.Text tokens = pieces @ [ "" ]
        && tokens
           |> List.forall (fun token -> line.Substring(token.Position, token.Text.Length) = token.Text))
