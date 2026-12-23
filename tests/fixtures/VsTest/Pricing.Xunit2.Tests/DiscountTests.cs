namespace Pricing.Tests;

public class DiscountTests
{
    [Theory]
    [InlineData(1, 0)]
    [InlineData(10, 5)]
    [InlineData(100, 20)]
    public void Percent_by_quantity(int quantity, int percent) => Assert.Equal(percent, Discount.Percent(quantity));

    [Fact]
    public void Apply_takes_the_discount_off() => Assert.Equal(95m, Discount.Apply(10m, 10));

    [Fact]
    [Trait("Category", "Slow")]
    public void Steps_counts_tens() => Assert.Equal(3, Discount.Steps(25));
}

public class ShippingTests
{
    [Fact]
    public void Free_from_seventy_five() => Assert.Equal(75, Discount.FreeShippingFrom);
}
