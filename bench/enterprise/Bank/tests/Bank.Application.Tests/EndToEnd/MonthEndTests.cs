using Bank.Application.MonthEnd;
using Bank.Application.Reporting;

namespace Bank.Application.Tests.EndToEnd;

/// <summary>Whole-bank scenarios: every product opened for a customer, then month-end and reporting over all of them.</summary>
public sealed class MonthEndTests(EndToEndFixture fixture) : IClassFixture<EndToEndFixture>
{
    private async Task<Customer> CustomerWithEveryProductAsync()
    {
        Customer customer = await fixture.NewCustomerAsync(income: 6000m);
        await using AsyncServiceScope scope = fixture.Provider.CreateAsyncScope();
        Assert.True((await fixture.Get<Bank.Application.Savings.SavingsService>(scope).OpenAsync(new ProductRequest(customer.Id, 2000m, 0, "EUR"), BankFixture.Token)).IsSuccess, "Savings");
        Assert.True((await fixture.Get<Bank.Application.Checking.CheckingService>(scope).OpenAsync(new ProductRequest(customer.Id, 2000m, 0, "EUR"), BankFixture.Token)).IsSuccess, "Checking");
        Assert.True((await fixture.Get<Bank.Application.TermDeposit.TermDepositService>(scope).OpenAsync(new ProductRequest(customer.Id, 2000m, 12, "EUR"), BankFixture.Token)).IsSuccess, "TermDeposit");
        Assert.True((await fixture.Get<Bank.Application.Rewards.RewardsService>(scope).OpenAsync(new ProductRequest(customer.Id, 2000m, 0, "EUR"), BankFixture.Token)).IsSuccess, "Rewards");
        Assert.True((await fixture.Get<Bank.Application.Mortgage.MortgageService>(scope).OpenAsync(new ProductRequest(customer.Id, 2000m, 60, "EUR"), BankFixture.Token)).IsSuccess, "Mortgage");
        Assert.True((await fixture.Get<Bank.Application.PersonalLoan.PersonalLoanService>(scope).OpenAsync(new ProductRequest(customer.Id, 2000m, 36, "EUR"), BankFixture.Token)).IsSuccess, "PersonalLoan");
        Assert.True((await fixture.Get<Bank.Application.CarLoan.CarLoanService>(scope).OpenAsync(new ProductRequest(customer.Id, 2000m, 36, "EUR"), BankFixture.Token)).IsSuccess, "CarLoan");
        Assert.True((await fixture.Get<Bank.Application.CreditCard.CreditCardService>(scope).OpenAsync(new ProductRequest(customer.Id, 2000m, 36, "EUR"), BankFixture.Token)).IsSuccess, "CreditCard");
        Assert.True((await fixture.Get<Bank.Application.Payments.PaymentsService>(scope).OpenAsync(new ProductRequest(customer.Id, 500m, 0, "EUR"), BankFixture.Token)).IsSuccess, "Payments");
        Assert.True((await fixture.Get<Bank.Application.Fraud.FraudService>(scope).OpenAsync(new ProductRequest(customer.Id, 500m, 0, "EUR"), BankFixture.Token)).IsSuccess, "Fraud");
        Assert.True((await fixture.Get<Bank.Application.ForeignExchange.ForeignExchangeService>(scope).OpenAsync(new ProductRequest(customer.Id, 500m, 0, "EUR"), BankFixture.Token)).IsSuccess, "ForeignExchange");
        Assert.True((await fixture.Get<Bank.Application.Compliance.ComplianceService>(scope).OpenAsync(new ProductRequest(customer.Id, 500m, 0, "EUR"), BankFixture.Token)).IsSuccess, "Compliance");
        return customer;
    }

    [Fact]
    public async Task Month_end_processes_every_product()
    {
        await CustomerWithEveryProductAsync();
        await using AsyncServiceScope scope = fixture.Provider.CreateAsyncScope();
        MonthEndReport report = await fixture.Get<MonthEndProcessor>(scope).RunAsync(MonthEndProcessor.LastDayOf(2026, 6), BankFixture.Token);
        Assert.Equal(12, report.Products.Count);
        Assert.True(report.Contracts >= 12);
        Assert.True(report.TotalCredited > 0m);
        Assert.True(report.TotalCharged > 0m);
        Assert.NotNull(report.Largest);
        Assert.Equal(report.Products.OrderBy(p => p.Product, StringComparer.Ordinal).Select(p => p.Product), report.Products.Select(p => p.Product));
    }

    [Fact]
    public async Task Reporting_shows_exposure_per_product_and_risk()
    {
        Customer customer = await CustomerWithEveryProductAsync();
        await using AsyncServiceScope scope = fixture.Provider.CreateAsyncScope();
        ReportingService reporting = fixture.Get<ReportingService>(scope);
        IReadOnlyList<ExposureLine> exposure = await reporting.ExposureAsync(BankFixture.Token);
        Assert.Equal(12, exposure.Count);
        Assert.All(exposure, line => Assert.True(line.Amount > 0m && line.Contracts > 0));
        IReadOnlyDictionary<RiskRating, decimal> byRisk = await reporting.ExposureByRiskAsync(BankFixture.Token);
        Assert.True(byRisk[RiskRating.Low] > 0m);
        IReadOnlyList<(Guid Customer, decimal Amount)> top = await reporting.TopCustomersAsync(3, BankFixture.Token);
        Assert.Equal(3, top.Count);
        Assert.True(top[0].Amount >= top[1].Amount);
        Assert.Contains(customer.Id, (await reporting.TopCustomersAsync(1000, BankFixture.Token)).Select(t => t.Customer));
    }

    [Fact]
    public async Task Month_end_is_refused_mid_month()
    {
        await using AsyncServiceScope scope = fixture.Provider.CreateAsyncScope();
        await Assert.ThrowsAsync<ArgumentException>(() => fixture.Get<MonthEndProcessor>(scope).RunAsync(new DateOnly(2026, 6, 15), BankFixture.Token));
    }

    [Theory]
    [InlineData(2026, 2, 28)]
    [InlineData(2028, 2, 29)]
    [InlineData(2026, 12, 31)]
    public void Last_day_of_a_month(int year, int month, int day) =>
        Assert.Equal(new DateOnly(year, month, day), MonthEndProcessor.LastDayOf(year, month));
}
