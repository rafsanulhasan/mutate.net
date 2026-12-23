namespace Calculator

/// Works out an expression by recursive descent. From loose to tight: + and -, then * / %, then a sign,
/// then ^ (right to left), then !.
[<Sealed>]
type Parser(tokens: Token list, variables: Map<string, float>) =
    let tokens = Array.ofList tokens
    let mutable next = 0

    let current () = tokens[next]

    let accept symbol =
        if current().Kind = TokenKind.Symbol && current().Text = symbol then
            next <- next + 1
            true
        else
            false

    let expect symbol =
        if not (accept symbol) then
            raise (CalculatorException $"expected '{symbol}' at {current().Position}")

    let variable name =
        match Map.tryFind name variables with
        | Some value -> value
        | None -> raise (CalculatorException $"unknown name '{name}'")

    let rec sum () =
        let rec more value =
            if accept "+" then more (value + product ())
            elif accept "-" then more (value - product ())
            else value

        more (product ())

    and product () =
        let rec more value =
            if accept "*" then
                more (value * signed ())
            elif accept "/" then
                more (Arithmetic.divide value (signed ()))
            elif accept "%" then
                more (Arithmetic.modulo value (signed ()))
            else
                value

        more (signed ())

    and signed () =
        if accept "-" then -(signed ())
        elif accept "+" then signed ()
        else power ()

    and power () =
        let value = postfix ()

        if accept "^" then
            Arithmetic.power value (signed ())
        else
            value

    and postfix () =
        let rec more value =
            if accept "!" then
                more (Arithmetic.factorial value)
            else
                value

        more (primary ())

    and primary () =
        let token = current ()

        match token.Kind with
        | TokenKind.Number ->
            next <- next + 1
            token.Value
        | TokenKind.Name ->
            next <- next + 1

            if accept "(" then
                Functions.call token.Text (arguments ())
            else
                variable token.Text
        | TokenKind.Symbol when accept "(" ->
            let value = sum ()
            expect ")"
            value
        | TokenKind.Symbol -> raise (CalculatorException $"unexpected '{token.Text}' at {token.Position}")
        | TokenKind.End -> raise (CalculatorException "the expression is not complete")

    and arguments () =
        let rec more values =
            let values = sum () :: values

            if accept "," then
                more values
            else
                expect ")"
                List.rev values

        if accept ")" then [] else more []

    member _.Evaluate() =
        let value = sum ()
        let rest = current ()

        if rest.Kind <> TokenKind.End then
            raise (CalculatorException $"unexpected '{rest.Text}' at {rest.Position}")

        value
