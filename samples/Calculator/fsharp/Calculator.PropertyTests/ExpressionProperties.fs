module Calculator.PropertyTests.ExpressionProperties

open Calculator
open FsCheck
open FsCheck.FSharp
open FsCheck.Xunit

/// An expression whose value is known without the parser.
type Expression =
    | Number of int
    | Negated of Expression
    | Sum of Expression * Expression
    | Difference of Expression * Expression
    | Product of Expression * Expression
    | Remainder of Expression * int
    | Squared of Expression

let rec private value expression =
    match expression with
    | Number number -> float number
    | Negated inner -> -(value inner)
    | Sum(left, right) -> value left + value right
    | Difference(left, right) -> value left - value right
    | Product(left, right) -> value left * value right
    | Remainder(left, divisor) -> value left - float divisor * floor (value left / float divisor)
    | Squared inner -> value inner * value inner

/// How tightly the outermost operation binds: sums, products, signs, powers, numbers.
let private strength expression =
    match expression with
    | Sum _
    | Difference _ -> 0
    | Product _
    | Remainder _ -> 1
    | Negated _ -> 2
    | Squared _ -> 3
    | Number _ -> 4

/// Writes an expression with parentheses only where the precedence asks for them.
let rec private render expression =
    let inside least inner =
        if strength inner < least then
            $"({render inner})"
        else
            render inner

    match expression with
    | Number number -> string number
    | Negated inner -> $"-{inside 2 inner}"
    | Sum(left, right) -> $"{inside 0 left} + {inside 1 right}"
    | Difference(left, right) -> $"{inside 0 left} - {inside 1 right}"
    | Product(left, right) -> $"{inside 1 left} * {inside 2 right}"
    | Remainder(left, divisor) -> $"{inside 1 left} %% {divisor}"
    | Squared inner -> $"{inside 4 inner} ^ 2"

let rec private renderWithAllParentheses expression =
    let render = renderWithAllParentheses

    match expression with
    | Number number -> $"({number})"
    | Negated inner -> $"(-{render inner})"
    | Sum(left, right) -> $"({render left}+{render right})"
    | Difference(left, right) -> $"({render left}-{render right})"
    | Product(left, right) -> $"({render left}*{render right})"
    | Remainder(left, divisor) -> $"({render left}%%{divisor})"
    | Squared inner -> $"({render inner}^2)"

/// Small whole numbers a few levels deep, so that every value on the way is exact.
let rec private expressionOf depth =
    let number = Gen.choose (0, 9) |> Gen.map Number

    if depth = 0 then
        number
    else
        let inner = expressionOf (depth - 1)

        Gen.oneof
            [
                number
                Gen.map Negated inner
                Gen.map2 (fun left right -> Sum(left, right)) inner inner
                Gen.map2 (fun left right -> Difference(left, right)) inner inner
                Gen.map2 (fun left right -> Product(left, right)) inner inner
                Gen.map2 (fun left divisor -> Remainder(left, divisor)) inner (Gen.choose (1, 9))
                Gen.map Squared (expressionOf (min (depth - 1) 1))
            ]

let private expressions = expressionOf 4 |> Arb.fromGen

let private evaluate text =
    Parser(Tokenizer.tokenize text, Map.empty).Evaluate()

[<Property(MaxTest = 300)>]
let ``A written expression evaluates to its value`` () =
    Prop.forAll expressions (fun expression -> evaluate (render expression) = value expression)

[<Property>]
let ``Parentheses that repeat the precedence change nothing`` () =
    Prop.forAll expressions (fun expression ->
        evaluate (renderWithAllParentheses expression) = evaluate (render expression))

[<Property>]
let ``Powers group from the right`` () =
    let small = Gen.choose (1, 3) |> Gen.map float

    Prop.forAll (Gen.zip3 small small small |> Arb.fromGen) (fun (a, b, c) ->
        evaluate $"{a} ^ {b} ^ {c}" = a ** (b ** c))

[<Property>]
let ``Functions take any number of arguments`` (NonEmptyArray(numbers: int16 array)) =
    let values = numbers |> Array.map float |> List.ofArray
    let arguments = numbers |> Array.map string |> String.concat ", "

    evaluate $"sum({arguments})" = Statistics.sum values
    && evaluate $"median({arguments})" = Statistics.median values
    && evaluate $"max({arguments}) - min({arguments})" = Statistics.largest values - Statistics.smallest values
