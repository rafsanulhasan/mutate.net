module Bank.PropertyTests.ScoringProperties

open Bank.Application
open Bank.Application.Compliance
open Bank.Application.ForeignExchange
open Bank.Application.Fraud
open Bank.Application.Payments
open FsCheck.FSharp
open FsCheck.Xunit

type private Scoring =
    {
        Name: string
        Score: RiskSignals -> int
        Decide: int -> Decision
        Fee: decimal -> bool -> decimal
        Summarize: RiskSignals list -> Map<Decision, int>
        MinimumFee: decimal
        MaximumFee: decimal
    }

let private scorings =
    [
        {
            Name = "Payments"
            Score = PaymentsCalculator.score
            Decide = PaymentsCalculator.decide
            Fee = PaymentsCalculator.fee
            Summarize = PaymentsCalculator.summarize
            MinimumFee = PaymentsCalculator.MinimumFee
            MaximumFee = PaymentsCalculator.MaximumFee
        }
        {
            Name = "Fraud"
            Score = FraudCalculator.score
            Decide = FraudCalculator.decide
            Fee = FraudCalculator.fee
            Summarize = FraudCalculator.summarize
            MinimumFee = FraudCalculator.MinimumFee
            MaximumFee = FraudCalculator.MaximumFee
        }
        {
            Name = "Foreign exchange"
            Score = ForeignExchangeCalculator.score
            Decide = ForeignExchangeCalculator.decide
            Fee = ForeignExchangeCalculator.fee
            Summarize = ForeignExchangeCalculator.summarize
            MinimumFee = ForeignExchangeCalculator.MinimumFee
            MaximumFee = ForeignExchangeCalculator.MaximumFee
        }
        {
            Name = "Compliance"
            Score = ComplianceCalculator.score
            Decide = ComplianceCalculator.decide
            Fee = ComplianceCalculator.fee
            Summarize = ComplianceCalculator.summarize
            MinimumFee = ComplianceCalculator.MinimumFee
            MaximumFee = ComplianceCalculator.MaximumFee
        }
    ]

/// The names of the products that break a law; a property holds when there are none.
let private exceptions law =
    scorings
    |> List.filter (not << law)
    |> List.map _.Name
    |> fun names -> names.IsEmpty |> Prop.label (String.concat ", " names)

let private flag = Gen.elements [ false; true ]

let private signals =
    gen {
        let! amount = Gen.choose (1, 30_000)
        let! countryMismatch = flag
        let! newDevice = flag
        let! recentAttempts = Gen.choose (0, 10)
        let! accountAgeDays = Gen.choose (0, 60)

        return
            {
                Amount = decimal amount
                CountryMismatch = countryMismatch
                NewDevice = newDevice
                RecentAttempts = recentAttempts
                AccountAgeDays = accountAgeDays
            }
    }

[<Property>]
let ``A worse signal never lowers the score or softens the decision`` () =
    Prop.forAll (Gen.zip signals signals |> Arb.fromGen) (fun (signals, other) ->
        let worse =
            {
                Amount = max signals.Amount other.Amount
                CountryMismatch = signals.CountryMismatch || other.CountryMismatch
                NewDevice = signals.NewDevice || other.NewDevice
                RecentAttempts = max signals.RecentAttempts other.RecentAttempts
                AccountAgeDays = min signals.AccountAgeDays other.AccountAgeDays
            }

        exceptions (fun scoring ->
            let score, worseScore = scoring.Score signals, scoring.Score worse

            0 <= score
            && score <= worseScore
            && worseScore <= 100
            && scoring.Decide score <= scoring.Decide worseScore))

[<Property>]
let ``The fee grows with the amount between its floor and its cap`` () =
    let amounts =
        Gen.choose (1, 5_000_000) |> Gen.map (fun cents -> decimal cents / 100m)

    Prop.forAll (Gen.two amounts |> Arb.fromGen) (fun (a, b) ->
        exceptions (fun scoring ->
            let smaller = scoring.Fee (min a b) false
            let larger = scoring.Fee (max a b) false

            scoring.MinimumFee <= smaller
            && smaller <= larger
            && larger <= scoring.Fee (max a b) true
            && scoring.Fee (max a b) true <= scoring.MaximumFee))

[<Property>]
let ``A summary counts every signal once`` () =
    Prop.forAll (Gen.listOf signals |> Arb.fromGen) (fun batch ->
        exceptions (fun scoring ->
            let summary = scoring.Summarize batch

            Seq.sum summary.Values = batch.Length
            && scoring.Summarize(batch @ batch) = Map.map (fun _ count -> 2 * count) summary))
