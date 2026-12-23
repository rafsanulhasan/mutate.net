/// Whole numbers in base 2 to 36.
module Calculator.NumberBases

[<Literal>]
let private Digits = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ"

let private requireBase numberBase =
    if numberBase < 2 || numberBase > 36 then
        raise (CalculatorException "the base must be 2 to 36")

let format (value: int64) numberBase =
    requireBase numberBase

    let rec write rest text =
        if rest > 0L then
            write (rest / int64 numberBase) (string Digits[int (rest % int64 numberBase)] + text)
        else
            text

    if value = 0L then "0"
    elif value < 0L then "-" + write (abs value) ""
    else write value ""

let parse (text: string) numberBase =
    requireBase numberBase
    let negative = text.StartsWith '-'
    let digits = if negative then text.Substring 1 else text

    if digits.Length = 0 then
        raise (CalculatorException "a number needs digits")

    let append value (c: char) =
        let digit = Digits.IndexOf c

        if digit < 0 || digit >= numberBase then
            raise (CalculatorException $"'{c}' is not a digit in base {numberBase}")

        value * int64 numberBase + int64 digit

    let value = digits.ToUpperInvariant() |> Seq.fold append 0L
    if negative then -value else value
