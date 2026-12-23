namespace Bank.Domain

open System

/// From low to high, so that ratings can be compared.
[<RequireQualifiedAccess>]
type RiskRating =
    | Low
    | Medium
    | High
    | Prohibited

[<RequireQualifiedAccess>]
type Segment =
    | Retail
    | Premier
    | Business

/// From low to high, so that tiers can be compared.
[<RequireQualifiedAccess>]
type ProductTier =
    | Bronze
    | Silver
    | Gold

/// A customer of the bank.
type Customer =
    {
        Id: Guid
        Name: string
        DateOfBirth: DateOnly
        Country: string
        Risk: RiskRating
        Segment: Segment
        MonthlyIncome: decimal
    }

    member this.AgeOn(today: DateOnly) =
        let age = today.Year - this.DateOfBirth.Year

        if this.DateOfBirth > today.AddYears -age then
            age - 1
        else
            age

    member this.IsAdultOn today = this.AgeOn today >= 18

    member this.DisplayName =
        if this.Segment = Segment.Business then
            $"{this.Name} (business)"
        else
            this.Name
