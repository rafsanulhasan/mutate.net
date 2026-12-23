using Bank.Domain;

namespace Bank.Domain.Tests;

public sealed class CustomerTests
{
    [Theory]
    [InlineData(2000, 6, 15, 26)]
    [InlineData(2000, 6, 16, 25)]
    [InlineData(2008, 6, 15, 18)]
    [InlineData(2008, 6, 16, 17)]
    public void Age_counts_full_years(int year, int month, int day, int age)
    {
        var customer = new Customer(Guid.NewGuid(), "A", new DateOnly(year, month, day), "NL", RiskRating.Low, Segment.Retail, 0m);
        Assert.Equal(age, customer.AgeOn(new DateOnly(2026, 6, 15)));
        Assert.Equal(age >= 18, customer.IsAdultOn(new DateOnly(2026, 6, 15)));
    }

    [Fact]
    public void Business_customers_are_labelled() =>
        Assert.Equal("Acme (business)", new Customer(Guid.NewGuid(), "Acme", new DateOnly(2000, 1, 1), "NL", RiskRating.Low, Segment.Business, 0m).DisplayName);

    [Theory]
    [InlineData("NL", "ABNA", 417164300L)]
    [InlineData("DE", "DEUT", 123456789L)]
    public void Iban_round_trip(string country, string bank, long number)
    {
        string iban = Iban.For(country, bank, number);
        Assert.StartsWith(country, iban, StringComparison.Ordinal);
        Assert.True(Iban.IsValid(iban));
        Assert.False(Iban.IsValid(iban[..^1] + (iban[^1] == '0' ? '1' : '0')));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("NL12")]
    [InlineData("NL91 ABNA 0417 1643 0!")]
    public void Invalid_ibans(string? iban) => Assert.False(Iban.IsValid(iban));

    [Fact]
    public void Results_carry_errors()
    {
        Result<int> ok = Result<int>.Ok(2);
        Assert.Equal(4, ok.Map(v => v * 2).Value);
        Result<int> failed = Result<int>.Fail(Error.NotFound("thing"));
        Assert.True(failed.Map(v => v * 2).HasError("thing.notFound"));
        Assert.False(failed.IsSuccess);
    }
}
