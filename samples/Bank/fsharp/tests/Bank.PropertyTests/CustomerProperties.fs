module Bank.PropertyTests.CustomerProperties

open System
open Bank.Application.Customers
open Bank.Domain
open FsCheck.FSharp
open FsCheck.Xunit

let private bornOn birthDate =
    {
        Id = Guid.Empty
        Name = "P"
        DateOfBirth = birthDate
        Country = "NL"
        Risk = RiskRating.Low
        Segment = Segment.Retail
        MonthlyIncome = 0m
    }

let private birthDates =
    Gen.choose (0, 36_000)
    |> Gen.map (fun days -> DateOnly(1920, 1, 1).AddDays days)
    |> Gen.where (fun date -> not (date.Month = 2 && date.Day = 29))

[<Property>]
let ``A birthday makes a customer a year older`` () =
    Prop.forAll (Gen.zip birthDates (Gen.choose (1, 100)) |> Arb.fromGen) (fun (birthDate, age) ->
        let customer = bornOn birthDate
        let birthday = birthDate.AddYears age

        customer.AgeOn birthday = age
        && customer.AgeOn(birthday.AddDays -1) = age - 1
        && customer.IsAdultOn birthday = (age >= 18))

[<Property>]
let ``A home country never adds risk`` (income: uint16) =
    let segments = Gen.elements [ Segment.Retail; Segment.Premier; Segment.Business ]
    let countries = Gen.elements [ "NL"; "BE"; "DE"; "LU"; "FR"; "PT"; "US" ]

    Prop.forAll (Gen.zip segments countries |> Arb.fromGen) (fun (segment, country) ->
        let riskIn country segment =
            CustomerService.InitialRisk
                {
                    Name = "P"
                    DateOfBirth = DateOnly(1980, 1, 1)
                    Country = country
                    Segment = segment
                    MonthlyIncome = decimal income
                }

        riskIn "NL" segment <= riskIn country segment
        && riskIn country Segment.Retail <= riskIn country segment)
