using Pricing;

namespace Pricing.Tests;

public class PricesTests
{
    [Fact]
    public void Tax_is_added() => Assert.Equal(120m, Prices.WithTax(100m, 0.2m));

    [Fact]
    public void Ten_items_get_a_discount() => Assert.Equal(90m, Prices.Discount(100m, 10));
}
