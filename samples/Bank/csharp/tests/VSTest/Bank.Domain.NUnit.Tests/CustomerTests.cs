using Bank.Domain;

namespace Bank.Domain.Tests;

public sealed class CustomerTests
{
    [TestCase(2000, 6, 15, 26)]
    [TestCase(2000, 6, 16, 25)]
    [TestCase(2008, 6, 15, 18)]
    [TestCase(2008, 6, 16, 17)]
    public void Age_counts_full_years(int year, int month, int day, int age)
    {
        var customer = new Customer(Guid.NewGuid(), "A", new DateOnly(year, month, day), "NL", RiskRating.Low, Segment.Retail, 0m);
        Assert.That(customer.AgeOn(new DateOnly(2026, 6, 15)), Is.EqualTo(age));
        Assert.That(customer.IsAdultOn(new DateOnly(2026, 6, 15)), Is.EqualTo(age >= 18));
    }

    [Test]
    public void Business_customers_are_labelled() =>
        Assert.That(new Customer(Guid.NewGuid(), "Acme", new DateOnly(2000, 1, 1), "NL", RiskRating.Low, Segment.Business, 0m).DisplayName, Is.EqualTo("Acme (business)"));

    [TestCase("NL", "ABNA", 417164300L)]
    [TestCase("DE", "DEUT", 123456789L)]
    public void Iban_round_trip(string country, string bank, long number)
    {
        string iban = Iban.For(country, bank, number);
        Assert.That(iban, Does.StartWith(country));
        Assert.That(Iban.IsValid(iban), Is.True);
        Assert.That(Iban.IsValid(iban[..^1] + (iban[^1] == '0' ? '1' : '0')), Is.False);
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("NL12")]
    [TestCase("NL91 ABNA 0417 1643 0!")]
    public void Invalid_ibans(string? iban) => Assert.That(Iban.IsValid(iban), Is.False);

    [Test]
    public void Results_carry_errors()
    {
        Result<int> ok = Result<int>.Ok(2);
        Assert.That(ok.Map(v => v * 2).Value, Is.EqualTo(4));
        Result<int> failed = Result<int>.Fail(Error.NotFound("thing"));
        Assert.That(failed.Map(v => v * 2).HasError("thing.notFound"), Is.True);
        Assert.That(failed.IsSuccess, Is.False);
    }
}
