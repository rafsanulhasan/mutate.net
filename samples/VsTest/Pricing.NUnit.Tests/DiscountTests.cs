namespace Pricing.Tests;

public class DiscountTests
{
    [TestCase(1, 0)]
    [TestCase(10, 5)]
    [TestCase(100, 20)]
    public void Percent_by_quantity(int quantity, int percent) => Assert.That(Discount.Percent(quantity), Is.EqualTo(percent));

    [Test]
    public void Apply_takes_the_discount_off() => Assert.That(Discount.Apply(10m, 10), Is.EqualTo(95m));

    [Test]
    [Category("Slow")]
    public void Steps_counts_tens() => Assert.That(Discount.Steps(25), Is.EqualTo(3));
}

public class ShippingTests
{
    [Test]
    [Explicit("Needs the price service.")]
    public void Only_runs_when_asked_for() => Assert.Fail("An explicit test ran.");

    [Test]
    public void Free_from_seventy_five() => Assert.That(Discount.FreeShippingFrom, Is.EqualTo(75));
}
