using Bank.Domain;

namespace Bank.Domain.Tests;

public sealed class MoneyTests
{
    [Test]
    [Arguments("10.25", "4.75", "15.00")]
    [Arguments("-3", "3", "0")]
    [Arguments("0.1", "0.2", "0.3")]
    public async Task Adding(string a, string b, string sum) =>
        await Assert.That(new Money(D(a), "EUR") + new Money(D(b), "EUR")).IsEqualTo(new Money(D(sum), "EUR"));

    [Test]
    public void Currencies_do_not_mix()
    {
        Assert.ThrowsExactly<CurrencyMismatchException>(() => _ = new Money(1m, "EUR") + new Money(1m, "USD"));
        Assert.ThrowsExactly<CurrencyMismatchException>(() => _ = new Money(1m, "EUR") > new Money(1m, "USD"));
    }

    [Test]
    public async Task Comparisons()
    {
        var one = new Money(1m, "EUR");
        var two = new Money(2m, "EUR");
        await Assert.That(two > one).IsTrue();
        await Assert.That(one < two).IsTrue();
        await Assert.That(one <= new Money(1m, "EUR")).IsTrue();
        await Assert.That(two >= one).IsTrue();
        await Assert.That(one >= two).IsFalse();
        await Assert.That(one - two).IsEqualTo(new Money(-1m, "EUR"));
        await Assert.That((one - two).IsNegative).IsTrue();
        await Assert.That((one - two).Abs()).IsEqualTo(one);
    }

    [Test]
    [Arguments("2.345", "EUR", "2.34")]
    [Arguments("2.355", "EUR", "2.36")]
    [Arguments("123.5", "JPY", "124")]
    public async Task Rounding_follows_the_currency(string amount, string currency, string expected) =>
        await Assert.That(new Money(D(amount), currency).Round().Amount).IsEqualTo(D(expected));

    [Test]
    public async Task Text() => await Assert.That(new Money(1234.5m, "EUR").ToString()).IsEqualTo("1,234.50 EUR");

    [Test]
    public async Task Currency_table()
    {
        await Assert.That(Currencies.IsSupported("CHF")).IsTrue();
        await Assert.That(Currencies.IsSupported("XYZ")).IsFalse();
        await Assert.That(Currencies.IsSupported(null)).IsFalse();
        await Assert.That(Currencies.DecimalPlaces("JPY")).IsEqualTo(0);
        await Assert.That(Currencies.DecimalPlaces("XYZ")).IsEqualTo(2);
        await Assert.That(Currencies.All.Count).IsEqualTo(6);
    }

    private static decimal D(string text) => decimal.Parse(text, System.Globalization.CultureInfo.InvariantCulture);
}
