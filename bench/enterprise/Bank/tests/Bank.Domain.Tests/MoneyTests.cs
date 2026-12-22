using Bank.Domain;

namespace Bank.Domain.Tests;

public sealed class MoneyTests
{
    [Theory]
    [InlineData("10.25", "4.75", "15.00")]
    [InlineData("-3", "3", "0")]
    [InlineData("0.1", "0.2", "0.3")]
    public void Adding(string a, string b, string sum) =>
        Assert.Equal(new Money(D(sum), "EUR"), new Money(D(a), "EUR") + new Money(D(b), "EUR"));

    [Fact]
    public void Currencies_do_not_mix()
    {
        Assert.Throws<CurrencyMismatchException>(() => new Money(1m, "EUR") + new Money(1m, "USD"));
        Assert.Throws<CurrencyMismatchException>(() => new Money(1m, "EUR") > new Money(1m, "USD"));
    }

    [Fact]
    public void Comparisons()
    {
        var one = new Money(1m, "EUR");
        var two = new Money(2m, "EUR");
        Assert.True(two > one);
        Assert.True(one < two);
        Assert.True(one <= new Money(1m, "EUR"));
        Assert.True(two >= one);
        Assert.False(one >= two);
        Assert.Equal(new Money(-1m, "EUR"), one - two);
        Assert.True((one - two).IsNegative);
        Assert.Equal(one, (one - two).Abs());
    }

    [Theory]
    [InlineData("2.345", "EUR", "2.34")]
    [InlineData("2.355", "EUR", "2.36")]
    [InlineData("123.5", "JPY", "124")]
    public void Rounding_follows_the_currency(string amount, string currency, string expected) =>
        Assert.Equal(D(expected), new Money(D(amount), currency).Round().Amount);

    [Fact]
    public void Text() => Assert.Equal("1,234.50 EUR", new Money(1234.5m, "EUR").ToString());

    [Fact]
    public void Currency_table()
    {
        Assert.True(Currencies.IsSupported("CHF"));
        Assert.False(Currencies.IsSupported("XYZ"));
        Assert.False(Currencies.IsSupported(null));
        Assert.Equal(0, Currencies.DecimalPlaces("JPY"));
        Assert.Equal(2, Currencies.DecimalPlaces("XYZ"));
        Assert.Equal(6, Currencies.All.Count);
    }

    private static decimal D(string text) => decimal.Parse(text, System.Globalization.CultureInfo.InvariantCulture);
}
