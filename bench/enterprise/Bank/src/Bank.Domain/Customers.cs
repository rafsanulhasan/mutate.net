namespace Bank.Domain;

public enum RiskRating
{
    Low,
    Medium,
    High,
    Prohibited,
}

public enum Segment
{
    Retail,
    Premier,
    Business,
}

public enum ProductTier
{
    Bronze,
    Silver,
    Gold,
}

/// <summary>A customer of the bank.</summary>
public sealed record Customer(Guid Id, string Name, DateOnly DateOfBirth, string Country, RiskRating Risk, Segment Segment, decimal MonthlyIncome)
{
    public int AgeOn(DateOnly today)
    {
        int age = today.Year - DateOfBirth.Year;
        if (DateOfBirth > today.AddYears(-age))
        {
            age--;
        }

        return age;
    }

    public bool IsAdultOn(DateOnly today) => AgeOn(today) >= 18;

    public string DisplayName => Segment == Segment.Business ? $"{Name} (business)" : Name;
}
