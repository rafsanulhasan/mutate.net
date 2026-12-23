namespace Pricing.Tests;

[TestClass]
public class DiscountTests
{
    [TestMethod]
    [DataRow(1, 0)]
    [DataRow(10, 5)]
    [DataRow(100, 20)]
    public void Percent_by_quantity(int quantity, int percent) => Assert.AreEqual(percent, Discount.Percent(quantity));

    [TestMethod]
    public void Apply_takes_the_discount_off() => Assert.AreEqual(95m, Discount.Apply(10m, 10));

    [TestMethod]
    [TestCategory("Slow")]
    public void Steps_counts_tens() => Assert.AreEqual(3, Discount.Steps(25));
}

[TestClass]
public class ShippingTests
{
    [TestMethod]
    public void Free_from_seventy_five() => Assert.AreEqual(75, Discount.FreeShippingFrom);
}
