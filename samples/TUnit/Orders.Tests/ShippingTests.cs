namespace Orders.Tests;

public class ShippingTests
{
    [Test]
    [Arguments(1, 0)]
    [Arguments(10, 5)]
    [Arguments(100, 20)]
    public async Task Percent_by_quantity(int quantity, int percent) =>
        await Assert.That(Shipping.Percent(quantity)).IsEqualTo(percent);

    [Test]
    [Category("Slow")]
    public async Task Parcels_hold_ten_items() => await Assert.That(Shipping.Parcels(25)).IsEqualTo(3);

    [Test]
    [MethodDataSource(nameof(Weights))]
    public async Task Weight_by_items(int items, int grams, int expected) =>
        await Assert.That(Shipping.Weight(items, grams)).IsEqualTo(expected);

    public static IEnumerable<(int Items, int Grams, int Expected)> Weights()
    {
        yield return (2, 100, 200);
        yield return (3, 5, 15);
    }

    [Test]
    public async Task Free_from_seventy_five() => await Assert.That(Shipping.FreeFrom).IsEqualTo(75);

    // Runs only when it is asked for by name: a mutation run must leave it out.
    [Test]
    [Explicit]
    public async Task Prints_a_label() => await Assert.That(Shipping.Untested(4)).IsFalse();
}

[Explicit]
public class ManualTests
{
    [Test]
    public async Task Checks_the_printer() => await Assert.That(Shipping.Untested(5)).IsFalse();
}

// Explicit too: the attribute is inherited.
public class ManualLabelTests : ManualTests
{
    [Test]
    public async Task Checks_the_label() => await Assert.That(Shipping.Untested(6)).IsFalse();
}
