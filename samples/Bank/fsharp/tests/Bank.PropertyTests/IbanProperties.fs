module Bank.PropertyTests.IbanProperties

open System
open Bank.Domain
open FsCheck.FSharp
open FsCheck.Xunit

let private lettersOf length =
    Gen.elements [ 'A' .. 'Z' ] |> Gen.arrayOfLength length |> Gen.map String

let private ibans =
    gen {
        let! country = lettersOf 2
        let! bank = lettersOf 4
        let! number = Gen.choose64 (0L, 9_999_999_999L)
        return Iban.create country bank number
    }

let private replaceAt position (c: char) (text: string) =
    text.Remove(position, 1).Insert(position, string c)

[<Property>]
let ``A created iban is valid however it is written`` () =
    Prop.forAll (Arb.fromGen ibans) (fun iban ->
        let groups = iban |> Seq.chunkBySize 4 |> Seq.map String |> String.concat " "

        Iban.isValid iban
        && Iban.isValid groups
        && Iban.isValid (groups.ToLowerInvariant()))

[<Property>]
let ``Changing any single digit breaks an iban`` () =
    Prop.forAll (Arb.fromGen ibans) (fun iban ->
        seq {
            for position in 0 .. iban.Length - 1 do
                if Char.IsAsciiDigit iban[position] then
                    for digit in '0' .. '9' do
                        if digit <> iban[position] then
                            iban |> replaceAt position digit
        }
        |> Seq.forall (not << Iban.isValid))

[<Property>]
let ``Swapping two different digits of the account number breaks an iban`` () =
    let cases = Gen.zip ibans (Gen.choose (8, 16)) |> Arb.fromGen

    Prop.forAll cases (fun (iban, position) ->
        let swapped =
            iban
            |> replaceAt position iban[position + 1]
            |> replaceAt (position + 1) iban[position]

        swapped = iban || not (Iban.isValid swapped))
