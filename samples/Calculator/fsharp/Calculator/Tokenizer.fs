/// Splits an expression into numbers, names and symbols.
module Calculator.Tokenizer

open System
open System.Globalization

[<Literal>]
let private Symbols = "+-*/%^!(),="

let private isDigit c = c >= '0' && c <= '9'

let private isLetter c =
    (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || c = '_'

/// The first position from here on whose character is not one of these.
let rec private skip isOneOfThese (text: string) position =
    if position < text.Length && isOneOfThese text[position] then
        skip isOneOfThese text (position + 1)
    else
        position

/// The end of digits, an optional fraction and an optional exponent ("12.5e-3").
let private numberEnd (text: string) start =
    let mantissaEnd = skip (fun c -> isDigit c || c = '.') text start

    if mantissaEnd < text.Length && text[mantissaEnd] = 'e' then
        let sign = mantissaEnd + 1

        let digits =
            if sign < text.Length && (text[sign] = '+' || text[sign] = '-') then
                sign + 1
            else
                sign

        if digits < text.Length && isDigit text[digits] then
            skip isDigit text digits
        else
            mantissaEnd
    else
        mantissaEnd

let tokenize (text: string) =
    let token kind value start finish =
        {
            Kind = kind
            Text = text.Substring(start, finish - start)
            Value = value
            Position = start
        }

    let rec read position tokens =
        if position >= text.Length then
            List.rev (token TokenKind.End 0.0 text.Length text.Length :: tokens)
        else
            match text[position] with
            | ' '
            | '\t' -> read (position + 1) tokens
            | c when isDigit c || c = '.' ->
                let finish = numberEnd text position
                let number = text.Substring(position, finish - position)

                match Double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture) with
                | true, value -> read finish (token TokenKind.Number value position finish :: tokens)
                | _ -> raise (CalculatorException $"'{number}' is not a number")
            | c when isLetter c ->
                let finish = skip (fun c -> isLetter c || isDigit c) text (position + 1)
                read finish (token TokenKind.Name 0.0 position finish :: tokens)
            | c when Symbols.Contains c ->
                read (position + 1) (token TokenKind.Symbol 0.0 position (position + 1) :: tokens)
            | c -> raise (CalculatorException $"unexpected '{c}' at {position}")

    read 0 []
