using Bank.Domain;

namespace Bank.Domain.Tests;

public sealed class CustomerTests
{
    [Test]
    [Arguments(2000, 6, 15, 26)]
    [Arguments(2000, 6, 16, 25)]
    [Arguments(2008, 6, 15, 18)]
    [Arguments(2008, 6, 16, 17)]
    public async Task Age_counts_full_years(int year, int month, int day, int age)
    {
        var customer = new Customer(Guid.NewGuid(), "A", new DateOnly(year, month, day), "NL", RiskRating.Low, Segment.Retail, 0m);
        await Assert.That(customer.AgeOn(new DateOnly(2026, 6, 15))).IsEqualTo(age);
        await Assert.That(customer.IsAdultOn(new DateOnly(2026, 6, 15))).IsEqualTo(age >= 18);
    }

    [Test]
    public async Task Business_customers_are_labelled() =>
        await Assert.That(new Customer(Guid.NewGuid(), "Acme", new DateOnly(2000, 1, 1), "NL", RiskRating.Low, Segment.Business, 0m).DisplayName).IsEqualTo("Acme (business)");

    [Test]
    [Arguments("NL", "ABNA", 417164300L)]
    [Arguments("DE", "DEUT", 123456789L)]
    public async Task Iban_round_trip(string country, string bank, long number)
    {
        string iban = Iban.For(country, bank, number);
        await Assert.That(iban).StartsWith(country);
        await Assert.That(Iban.IsValid(iban)).IsTrue();
        await Assert.That(Iban.IsValid(iban[..^1] + (iban[^1] == '0' ? '1' : '0'))).IsFalse();
    }

    [Test]
    [Arguments(null)]
    [Arguments("")]
    [Arguments("NL12")]
    [Arguments("NL91 ABNA 0417 1643 0!")]
    public async Task Invalid_ibans(string? iban) => await Assert.That(Iban.IsValid(iban)).IsFalse();

    [Test]
    public async Task Results_carry_errors()
    {
        Result<int> ok = Result<int>.Ok(2);
        await Assert.That(ok.Map(v => v * 2).Value).IsEqualTo(4);
        Result<int> failed = Result<int>.Fail(Error.NotFound("thing"));
        await Assert.That(failed.Map(v => v * 2).HasError("thing.notFound")).IsTrue();
        await Assert.That(failed.IsSuccess).IsFalse();
    }
}
