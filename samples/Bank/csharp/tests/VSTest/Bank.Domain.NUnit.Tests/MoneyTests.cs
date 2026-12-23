using Bank.Domain;

namespace Bank.Domain.Tests;

public sealed class MoneyTests
{
    [TestCase("10.25", "4.75", "15.00")]
    [TestCase("-3", "3", "0")]
    [TestCase("0.1", "0.2", "0.3")]
    public void Adding(string a, string b, string sum) =>
        Assert.That(new Money(D(a), "EUR") + new Money(D(b), "EUR"), Is.EqualTo(new Money(D(sum), "EUR")));

    [Test]
    public void Currencies_do_not_mix()
    {
        Assert.That(() => new Money(1m, "EUR") + new Money(1m, "USD"), Throws.TypeOf<CurrencyMismatchException>());
        Assert.That(() => new Money(1m, "EUR") > new Money(1m, "USD"), Throws.TypeOf<CurrencyMismatchException>());
    }

    [Test]
    public void Comparisons()
    {
        var one = new Money(1m, "EUR");
        var two = new Money(2m, "EUR");
        Assert.That(two > one, Is.True);
        Assert.That(one < two, Is.True);
        Assert.That(one <= new Money(1m, "EUR"), Is.True);
        Assert.That(two >= one, Is.True);
        Assert.That(one >= two, Is.False);
        Assert.That(one - two, Is.EqualTo(new Money(-1m, "EUR")));
        Assert.That((one - two).IsNegative, Is.True);
        Assert.That((one - two).Abs(), Is.EqualTo(one));
    }

    [TestCase("2.345", "EUR", "2.34")]
    [TestCase("2.355", "EUR", "2.36")]
    [TestCase("123.5", "JPY", "124")]
    public void Rounding_follows_the_currency(string amount, string currency, string expected) =>
        Assert.That(new Money(D(amount), currency).Round().Amount, Is.EqualTo(D(expected)));

    [Test]
    public void Text() => Assert.That(new Money(1234.5m, "EUR").ToString(), Is.EqualTo("1,234.50 EUR"));

    [Test]
    public void Currency_table()
    {
        Assert.That(Currencies.IsSupported("CHF"), Is.True);
        Assert.That(Currencies.IsSupported("XYZ"), Is.False);
        Assert.That(Currencies.IsSupported(null), Is.False);
        Assert.That(Currencies.DecimalPlaces("JPY"), Is.EqualTo(0));
        Assert.That(Currencies.DecimalPlaces("XYZ"), Is.EqualTo(2));
        Assert.That(Currencies.All.Count, Is.EqualTo(6));
    }

    private static decimal D(string text) => decimal.Parse(text, System.Globalization.CultureInfo.InvariantCulture);
}
