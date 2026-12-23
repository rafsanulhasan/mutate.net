module Bank.Domain.UnitTests.CustomerTests

open System
open Bank.Domain
open Xunit

let private customer name birthDate segment =
    {
        Id = Guid.NewGuid()
        Name = name
        DateOfBirth = birthDate
        Country = "NL"
        Risk = RiskRating.Low
        Segment = segment
        MonthlyIncome = 0m
    }

[<Theory>]
[<InlineData(2000, 6, 15, 26)>]
[<InlineData(2000, 6, 16, 25)>]
[<InlineData(2008, 6, 15, 18)>]
[<InlineData(2008, 6, 16, 17)>]
let ``Age counts full years`` (year: int) (month: int) (day: int) age =
    let customer = customer "A" (DateOnly(year, month, day)) Segment.Retail
    let today = DateOnly(2026, 6, 15)
    Assert.Equal(age, customer.AgeOn today)
    Assert.Equal(age >= 18, customer.IsAdultOn today)

[<Fact>]
let ``Business customers are labelled`` () =
    let customer = customer "Acme" (DateOnly(2000, 1, 1)) Segment.Business
    Assert.Equal("Acme (business)", customer.DisplayName)

[<Theory>]
[<InlineData("NL", "ABNA", 417164300L)>]
[<InlineData("DE", "DEUT", 123456789L)>]
let ``Iban round trip`` country bank number =
    let iban = Iban.create country bank number
    Assert.StartsWith(country, iban, StringComparison.Ordinal)
    Assert.True(Iban.isValid iban)

    let otherLastDigit = if iban.EndsWith '0' then "1" else "0"
    Assert.False(Iban.isValid (iban.Substring(0, iban.Length - 1) + otherLastDigit))

[<Theory>]
[<InlineData("")>]
[<InlineData("NL12")>]
[<InlineData("NL91 ABNA 0417 1643 0!")>]
let ``Invalid ibans`` iban = Assert.False(Iban.isValid iban)

[<Fact>]
let ``Results carry errors`` () =
    let double: Outcome<int> -> Outcome<int> = Result.map (fun value -> value * 2)
    Assert.Equal(Ok 4, double (Ok 2))

    let failed = double (Outcome.notFound "thing")
    Assert.True(failed |> Outcome.hasError "thing.notFound")
    Assert.True failed.IsError
