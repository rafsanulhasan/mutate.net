module Bank.PropertyTests.DepositProperties

open Bank.Application.Checking
open Bank.Application.Rewards
open Bank.Application.Savings
open Bank.Application.TermDeposit
open FsCheck.FSharp
open FsCheck.Xunit

type private Deposit =
    {
        Name: string
        AnnualRate: decimal -> int -> decimal
        MonthlyInterest: decimal -> int -> decimal
        Fee: decimal -> int -> decimal
        Project: decimal -> int -> int -> decimal
        InterestSchedule: decimal -> int -> int -> decimal list
        BaseRate: decimal
        RateCap: decimal
        FeeCap: decimal
    }

let private deposits =
    [
        {
            Name = "Savings"
            AnnualRate = SavingsCalculator.annualRate
            MonthlyInterest = SavingsCalculator.monthlyInterest
            Fee = SavingsCalculator.fee
            Project = SavingsCalculator.project
            InterestSchedule = SavingsCalculator.interestSchedule
            BaseRate = SavingsCalculator.BaseRate
            RateCap = SavingsCalculator.RateCap
            FeeCap = SavingsCalculator.FeeCap
        }
        {
            Name = "Checking"
            AnnualRate = CheckingCalculator.annualRate
            MonthlyInterest = CheckingCalculator.monthlyInterest
            Fee = CheckingCalculator.fee
            Project = CheckingCalculator.project
            InterestSchedule = CheckingCalculator.interestSchedule
            BaseRate = CheckingCalculator.BaseRate
            RateCap = CheckingCalculator.RateCap
            FeeCap = CheckingCalculator.FeeCap
        }
        {
            Name = "Term deposit"
            AnnualRate = TermDepositCalculator.annualRate
            MonthlyInterest = TermDepositCalculator.monthlyInterest
            Fee = TermDepositCalculator.fee
            Project = TermDepositCalculator.project
            InterestSchedule = TermDepositCalculator.interestSchedule
            BaseRate = TermDepositCalculator.BaseRate
            RateCap = TermDepositCalculator.RateCap
            FeeCap = TermDepositCalculator.FeeCap
        }
        {
            Name = "Rewards"
            AnnualRate = RewardsCalculator.annualRate
            MonthlyInterest = RewardsCalculator.monthlyInterest
            Fee = RewardsCalculator.fee
            Project = RewardsCalculator.project
            InterestSchedule = RewardsCalculator.interestSchedule
            BaseRate = RewardsCalculator.BaseRate
            RateCap = RewardsCalculator.RateCap
            FeeCap = RewardsCalculator.FeeCap
        }
    ]

/// The names of the products that break a law; a property holds when there are none.
let private exceptions law =
    deposits
    |> List.filter (not << law)
    |> List.map _.Name
    |> fun names -> names.IsEmpty |> Prop.label (String.concat ", " names)

/// Half of the balances are around the minimum balances, where fees start.
let private balances =
    Gen.oneof [ Gen.choose (0, 200_000); Gen.choose (0, 15_000_000) ]
    |> Gen.map (fun cents -> decimal cents / 100m)

let private months = Gen.choose (0, 36)

/// Two values, the smaller one first.
let private ordered values =
    Gen.two values |> Gen.map (fun (a, b) -> min a b, max a b)

[<Property>]
let ``The rate grows with balance and tenure between the base and the cap`` () =
    Prop.forAll (Gen.zip (ordered balances) (ordered months) |> Arb.fromGen) (fun ((less, more), (earlier, later)) ->
        exceptions (fun deposit ->
            let rate = deposit.AnnualRate less earlier

            deposit.BaseRate <= rate
            && rate <= deposit.AnnualRate more later
            && deposit.AnnualRate more later <= deposit.RateCap))

[<Property>]
let ``Twelve months of interest are a year at the annual rate`` () =
    Prop.forAll (Gen.zip balances months |> Arb.fromGen) (fun (balance, tenure) ->
        exceptions (fun deposit ->
            let year = 12m * deposit.MonthlyInterest balance tenure
            abs (year - balance * deposit.AnnualRate balance tenure) <= 0.06m))

[<Property>]
let ``A debt earns no interest`` () =
    Prop.forAll (Gen.zip balances months |> Arb.fromGen) (fun (balance, tenure) ->
        exceptions (fun deposit -> deposit.MonthlyInterest -balance tenure = 0m))

[<Property>]
let ``The fee grows with transactions and falls with balance up to its cap`` () =
    let transactions = ordered (Gen.choose (0, 500))

    Prop.forAll (Gen.zip (ordered balances) transactions |> Arb.fromGen) (fun ((less, more), (few, many)) ->
        exceptions (fun deposit ->
            let lowest = deposit.Fee more few
            let highest = deposit.Fee less many

            0m <= lowest
            && lowest <= deposit.Fee less few
            && deposit.Fee less few <= highest
            && highest <= deposit.FeeCap))

[<Property>]
let ``A projected month adds its interest and takes its fee`` () =
    Prop.forAll (Gen.zip balances months |> Arb.fromGen) (fun (balance, tenure) ->
        exceptions (fun deposit ->
            let gain = deposit.Project balance 1 tenure - balance
            gain = deposit.MonthlyInterest balance tenure - deposit.Fee balance 0))

[<Property>]
let ``Projecting in two steps is projecting at once`` () =
    Prop.forAll (Gen.zip3 balances months months |> Arb.fromGen) (fun (balance, first, second) ->
        exceptions (fun deposit ->
            let halfway = deposit.Project balance first 0
            deposit.Project halfway second first = deposit.Project balance (first + second) 0))

[<Property>]
let ``The schedule lists the interest of each month`` () =
    Prop.forAll (Gen.zip3 balances months months |> Arb.fromGen) (fun (balance, count, tenure) ->
        exceptions (fun deposit ->
            let schedule = deposit.InterestSchedule balance count tenure

            schedule.Length = count
            && schedule
               |> List.indexed
               |> List.forall (fun (month, interest) -> interest = deposit.MonthlyInterest balance (tenure + month))))
