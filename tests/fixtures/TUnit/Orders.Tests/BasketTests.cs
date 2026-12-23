namespace Orders.Tests;

/// <summary>Shared by the tests of a class, set up before the first of them.</summary>
public sealed class Prices : TUnit.Core.Interfaces.IAsyncInitializer
{
    public int[] Values { get; private set; } = [];

    public Task InitializeAsync()
    {
        Values = [20, 30, 40];
        return Task.CompletedTask;
    }
}

[ClassDataSource<Prices>(Shared = SharedType.PerClass)]
public class BasketTests(Prices prices)
{
    private readonly Basket _basket = new();

    [Before(Test)]
    public void Fill()
    {
        foreach (int price in prices.Values)
        {
            _basket.Add(price);
        }
    }

    [Test]
    public async Task Total_takes_the_rebate_off() => await Assert.That(_basket.Total()).IsEqualTo(80);

    [Test]
    [Repeat(1)]
    public async Task Total_is_the_same_later() => await Assert.That(await _basket.TotalAsync()).IsEqualTo(80);

    [Test]
    public async Task A_negative_price_is_refused() =>
        await Assert.That(() => _basket.Add(-1)).Throws<ArgumentOutOfRangeException>();

    [Test]
    [Skip("Not built yet")]
    public async Task Taxes_are_added() => await Assert.That(_basket.Total()).IsEqualTo(100);
}

[NotInParallel]
public class CheckoutTests
{
    private static readonly Basket s_basket = new();
    private static bool s_filled;

    [Test]
    public async Task Fills_the_basket()
    {
        if (!s_filled)
        {
            s_basket.Add(5);
            s_filled = true;
        }

        await Assert.That(s_basket.Count).IsEqualTo(1);
    }

    // Needs the test above: running this one runs that one first.
    [Test]
    [DependsOn(nameof(Fills_the_basket))]
    public async Task Pays_the_total() => await Assert.That(s_basket.Total()).IsEqualTo(5);
}
