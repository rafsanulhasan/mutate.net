namespace Bank.Domain.Products;

/// <summary>Who may hold a Fraud product, and on which terms.</summary>
public static class FraudPolicy
{
    private static readonly string[] AllowedCountries = ["NL", "BE", "DE", "FR", "LU", "IT", "ES"];

    public const int MinAge = 0;

    public const int MaxAge = 150;

    public static bool IsEligible(Customer customer, DateOnly today)
    {
        int age = customer.AgeOn(today);
        if (age < MinAge || age > MaxAge)
        {
            return false;
        }

        if (customer.Risk == RiskRating.Prohibited)
        {
            return false;
        }

        return AllowedCountries.Contains(customer.Country);
    }

    public static ProductTier TierFor(Customer customer, decimal amount) => customer.Segment switch
    {
        Segment.Premier when amount >= 20000m => ProductTier.Gold,
        Segment.Premier => ProductTier.Silver,
        Segment.Business => amount >= 40000m ? ProductTier.Gold : ProductTier.Silver,
        _ => amount >= 5000m ? ProductTier.Silver : ProductTier.Bronze,
    };

    public static decimal TierDiscount(ProductTier tier) => tier switch
    {
        ProductTier.Gold => 0.0100m,
        ProductTier.Silver => 0.0050m,
        _ => 0m,
    };

    public static bool NeedsManualReview(Customer customer, decimal amount) =>
        customer.Risk == RiskRating.High || (customer.Risk == RiskRating.Medium && amount > 60000m);
}
