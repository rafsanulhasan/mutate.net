namespace Pricing.Tests;

[TestClass]
public class DiscountTests
{
    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public void Percent_for_the_quantity_in_the_run_settings() =>
        Assert.AreEqual(5, Discount.Percent(int.Parse((string)TestContext.Properties["quantity"]!)));

    [TestMethod]
    public void Apply_in_the_region_of_the_run_settings()
    {
        Assert.AreEqual("north", Environment.GetEnvironmentVariable("PRICING_REGION"));
        Assert.AreEqual(95m, Discount.Apply(10m, 10));
    }

    // Kills a mutant only when MapInconclusiveToFailed of the settings applies.
    [TestMethod]
    public void Steps_counts_tens()
    {
        if (Discount.Steps(25) != 3)
        {
            Assert.Inconclusive();
        }
    }

    [TestMethod]
    [TestCategory("Broken")]
    public void Fails_and_is_filtered_out() => Assert.Fail();
}
