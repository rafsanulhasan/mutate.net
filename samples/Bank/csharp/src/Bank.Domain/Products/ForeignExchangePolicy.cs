namespace Bank.Domain.Products;

/// <summary>Who may hold a ForeignExchange product, and on which terms.</summary>
public static class ForeignExchangePolicy
{
    private static readonly string[] AllowedCountries = ["NL", "BE", "DE", "FR"];

    public const int MinAge = 18;

    public const int MaxAge = 120;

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
        Segment.Premier when amount >= 30000m => ProductTier.Gold,
        Segment.Premier => ProductTier.Silver,
        Segment.Business => amount >= 60000m ? ProductTier.Gold : ProductTier.Silver,
        _ => amount >= 7500m ? ProductTier.Silver : ProductTier.Bronze,
    };

    public static decimal TierDiscount(ProductTier tier) => tier switch
    {
        ProductTier.Gold => 0.0100m,
        ProductTier.Silver => 0.0050m,
        _ => 0m,
    };

    public static bool NeedsManualReview(Customer customer, decimal amount) =>
        customer.Risk == RiskRating.High || (customer.Risk == RiskRating.Medium && amount > 90000m);
}
