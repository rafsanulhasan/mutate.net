module Bank.PropertyTests.LoanProperties

open Bank.Application.CarLoan
open Bank.Application.CreditCard
open Bank.Application.Mortgage
open Bank.Application.PersonalLoan
open Bank.Domain
open FsCheck.FSharp
open FsCheck.Xunit

/// The parts of an amortization line, the same for every loan.
type private Line =
    {
        Month: int
        Payment: decimal
        Interest: decimal
        Principal: decimal
        Remaining: decimal
    }

type private Loan =
    {
        Name: string
        Apr: RiskRating -> int -> decimal
        MonthlyPayment: decimal -> int -> decimal -> decimal
        TotalInterest: decimal -> int -> decimal -> decimal
        IsAffordable: decimal -> decimal -> bool
        Schedule: decimal -> int -> decimal -> Line list
        MinApr: decimal
        MaxApr: decimal
    }

let private loans =
    [
        {
            Name = "Mortgage"
            Apr = MortgageCalculator.apr
            MonthlyPayment = MortgageCalculator.monthlyPayment
            TotalInterest = MortgageCalculator.totalInterest
            IsAffordable = MortgageCalculator.isAffordable
            Schedule =
                fun principal months rate ->
                    [
                        for line in MortgageCalculator.schedule principal months rate ->
                            {
                                Month = line.Month
                                Payment = line.Payment
                                Interest = line.Interest
                                Principal = line.Principal
                                Remaining = line.Remaining
                            }
                    ]
            MinApr = MortgageCalculator.MinApr
            MaxApr = MortgageCalculator.MaxApr
        }
        {
            Name = "Personal loan"
            Apr = PersonalLoanCalculator.apr
            MonthlyPayment = PersonalLoanCalculator.monthlyPayment
            TotalInterest = PersonalLoanCalculator.totalInterest
            IsAffordable = PersonalLoanCalculator.isAffordable
            Schedule =
                fun principal months rate ->
                    [
                        for line in PersonalLoanCalculator.schedule principal months rate ->
                            {
                                Month = line.Month
                                Payment = line.Payment
                                Interest = line.Interest
                                Principal = line.Principal
                                Remaining = line.Remaining
                            }
                    ]
            MinApr = PersonalLoanCalculator.MinApr
            MaxApr = PersonalLoanCalculator.MaxApr
        }
        {
            Name = "Car loan"
            Apr = CarLoanCalculator.apr
            MonthlyPayment = CarLoanCalculator.monthlyPayment
            TotalInterest = CarLoanCalculator.totalInterest
            IsAffordable = CarLoanCalculator.isAffordable
            Schedule =
                fun principal months rate ->
                    [
                        for line in CarLoanCalculator.schedule principal months rate ->
                            {
                                Month = line.Month
                                Payment = line.Payment
                                Interest = line.Interest
                                Principal = line.Principal
                                Remaining = line.Remaining
                            }
                    ]
            MinApr = CarLoanCalculator.MinApr
            MaxApr = CarLoanCalculator.MaxApr
        }
        {
            Name = "Credit card"
            Apr = CreditCardCalculator.apr
            MonthlyPayment = CreditCardCalculator.monthlyPayment
            TotalInterest = CreditCardCalculator.totalInterest
            IsAffordable = CreditCardCalculator.isAffordable
            Schedule =
                fun principal months rate ->
                    [
                        for line in CreditCardCalculator.schedule principal months rate ->
                            {
                                Month = line.Month
                                Payment = line.Payment
                                Interest = line.Interest
                                Principal = line.Principal
                                Remaining = line.Remaining
                            }
                    ]
            MinApr = CreditCardCalculator.MinApr
            MaxApr = CreditCardCalculator.MaxApr
        }
    ]

/// The names of the products that break a law; a property holds when there are none.
let private exceptions law =
    loans
    |> List.filter (not << law)
    |> List.map _.Name
    |> fun names -> names.IsEmpty |> Prop.label (String.concat ", " names)

/// A principal, a number of months and an annual rate.
let private terms =
    Gen.zip3
        (Gen.choose (100_000, 10_000_000) |> Gen.map (fun cents -> decimal cents / 100m))
        (Gen.choose (1, 120))
        (Gen.choose (0, 2_000) |> Gen.map (fun points -> decimal points / 10_000m))
    |> Arb.fromGen

[<Property>]
let ``The principal parts add up to the loan`` () =
    Prop.forAll terms (fun (principal, months, rate) ->
        exceptions (fun loan ->
            let lines = loan.Schedule principal months rate

            List.map _.Month lines = [ 1..months ]
            && List.sumBy _.Principal lines = principal
            && (List.last lines).Remaining = 0m))

[<Property>]
let ``Each line starts from what the line before left`` () =
    Prop.forAll terms (fun (principal, months, rate) ->
        exceptions (fun loan ->
            let lines = loan.Schedule principal months rate
            let before = principal :: List.map _.Remaining lines |> List.take lines.Length

            List.forall2
                (fun owed line ->
                    line.Payment = line.Interest + line.Principal
                    && line.Remaining = owed - line.Principal
                    && abs (line.Interest - owed * rate / 12m) <= 0.005m)
                before
                lines))

[<Property>]
let ``The last payment is about as large as the others`` () =
    Prop.forAll terms (fun (principal, months, rate) ->
        exceptions (fun loan ->
            let payment = loan.MonthlyPayment principal months rate
            let lines = loan.Schedule principal months rate

            // Every month can be a cent off by rounding, and those cents bear interest until the end.
            let tolerance = 0.01m * decimal months * pown (1m + rate / 12m) months

            abs ((List.last lines).Payment - payment) <= tolerance
            && abs (loan.TotalInterest principal months rate - List.sumBy _.Interest lines)
               <= tolerance))

[<Property>]
let ``A longer loan costs less a month and more in total`` () =
    Prop.forAll terms (fun (principal, months, rate) ->
        exceptions (fun loan ->
            // Rounding can hide the difference by half a cent a month.
            let tolerance = 0.005m * decimal (2 * months + 12)

            loan.MonthlyPayment principal (months + 12) rate < loan.MonthlyPayment principal months rate
            && loan.TotalInterest principal (months + 12) rate
               >= loan.TotalInterest principal months rate - tolerance))

[<Property>]
let ``The rate grows with risk and term within its bounds`` () =
    let ratings =
        [ RiskRating.Low; RiskRating.Medium; RiskRating.High; RiskRating.Prohibited ]

    Prop.forAll (Gen.choose (1, 360) |> Gen.two |> Arb.fromGen) (fun (a, b) ->
        exceptions (fun loan ->
            let ratesFor months =
                ratings |> List.map (fun risk -> loan.Apr risk months)

            let shorter, longer = ratesFor (min a b), ratesFor (max a b)

            shorter = List.sort shorter
            && List.forall2 (<=) shorter longer
            && shorter @ longer
               |> List.forall (fun apr -> loan.MinApr <= apr && apr <= loan.MaxApr)))

[<Property>]
let ``What is affordable stays so with a lower payment or a higher income`` (less: uint16) (more: uint16) =
    let payment = Gen.choose (1, 2_000) |> Gen.map decimal |> Arb.fromGen

    Prop.forAll payment (fun payment ->
        let lower, higher = decimal (min less more), decimal (max less more)

        exceptions (fun loan ->
            loan.IsAffordable payment lower <= loan.IsAffordable payment higher
            && loan.IsAffordable payment higher <= loan.IsAffordable (payment / 2m) higher
            && not (loan.IsAffordable payment 0m)
            && not (loan.IsAffordable (payment + higher) higher)))
