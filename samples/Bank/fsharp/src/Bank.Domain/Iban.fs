/// Builds and checks account numbers in IBAN form.
module Bank.Domain.Iban

open System
open System.Globalization
open System.Numerics

let private mod97 (text: string) =
    let digits =
        text
        |> String.collect (fun c ->
            if Char.IsLetter c then
                string (int c - int 'A' + 10)
            else
                string c)

    int (BigInteger.Parse(digits, CultureInfo.InvariantCulture) % 97I)

let create (country: string) (bank: string) (number: int64) =
    let country = country.ToUpperInvariant()

    let bban =
        bank.ToUpperInvariant() + number.ToString("D10", CultureInfo.InvariantCulture)

    let check = 98 - mod97 (bban + country + "00")
    $"{country}{check:D2}{bban}"

let isValid (iban: string) =
    let compact = iban.Replace(" ", "").ToUpperInvariant()

    if compact.Length < 15 || compact.Length > 34 then
        false
    elif not (compact |> Seq.forall Char.IsAsciiLetterOrDigit) then
        false
    else
        mod97 (compact.Substring 4 + compact.Substring(0, 4)) = 1
