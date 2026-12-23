namespace Bank.Application.Tests.Core;

[Collection("Bank")]
public sealed class CustomerServiceTests(BankFixture fixture)
{
    [Theory]
    [InlineData("NL", Segment.Retail, "4000", RiskRating.Low)]
    [InlineData("NL", Segment.Business, "4000", RiskRating.Medium)]
    [InlineData("PT", Segment.Retail, "4000", RiskRating.Medium)]
    [InlineData("PT", Segment.Business, "0", RiskRating.High)]
    [InlineData("DE", Segment.Retail, "60000", RiskRating.Medium)]
    [InlineData("LU", Segment.Premier, "0", RiskRating.Medium)]
    public void Initial_risk_adds_up_points(string country, Segment segment, string income, RiskRating expected) =>
        Assert.Equal(expected, CustomerService.InitialRisk(new RegisterCustomer("A", new DateOnly(1980, 1, 1), country, segment, decimal.Parse(income, System.Globalization.CultureInfo.InvariantCulture))));

    [Theory]
    [InlineData("", "NL", "name.required")]
    [InlineData("Ann", "nl", "country.format")]
    [InlineData("Ann", "XX", "country.sanctioned")]
    public async Task Invalid_registrations_are_refused(string name, string country, string code)
    {
        await using AsyncServiceScope scope = fixture.Provider.CreateAsyncScope();
        Result<Customer> result = await fixture.Get<CustomerService>(scope).RegisterAsync(new RegisterCustomer(name, new DateOnly(1990, 1, 1), country, Segment.Retail, 1000m), BankFixture.Token);
        Assert.True(result.HasError(code));
    }

    [Fact]
    public async Task A_birth_date_in_the_future_is_refused()
    {
        await using AsyncServiceScope scope = fixture.Provider.CreateAsyncScope();
        Result<Customer> result = await fixture.Get<CustomerService>(scope).RegisterAsync(new RegisterCustomer("Ann", new DateOnly(2027, 1, 1), "NL", Segment.Retail, 1000m), BankFixture.Token);
        Assert.True(result.HasError("dob.future"));
    }

    [Fact]
    public async Task Registration_trims_the_name_and_stores_the_customer()
    {
        await using AsyncServiceScope scope = fixture.Provider.CreateAsyncScope();
        Result<Customer> result = await fixture.Get<CustomerService>(scope).RegisterAsync(new RegisterCustomer("  Ann Smit ", new DateOnly(1990, 1, 1), "NL", Segment.Retail, 1000m), BankFixture.Token);
        Assert.Equal("Ann Smit", result.Value!.Name);
        Assert.NotNull(await fixture.Get<ICustomerRepository>(scope).GetAsync(result.Value.Id, BankFixture.Token));
    }

    [Fact]
    public async Task Risk_review_raises_the_rating_of_deeply_overdrawn_customers()
    {
        Customer customer = await fixture.NewCustomerAsync(income: 100m);
        await using AsyncServiceScope scope = fixture.Provider.CreateAsyncScope();
        var accounts = fixture.Get<Accounts.AccountService>(scope);
        Account account = (await accounts.OpenAsync(customer.Id, "CUR", "EUR", 1000m, BankFixture.Token)).Value!;
        await accounts.WithdrawAsync(account.Id, 400m, "x", BankFixture.Token);
        Result<Customer> reviewed = await fixture.Get<CustomerService>(scope).ReviewRiskAsync(customer.Id, BankFixture.Token);
        Assert.Equal(RiskRating.Medium, reviewed.Value!.Risk);
    }

    [Fact]
    public async Task Risk_review_lowers_medium_customers_in_good_standing()
    {
        Customer customer = await fixture.NewCustomerAsync(segment: Segment.Business);
        Assert.Equal(RiskRating.Medium, customer.Risk);
        await using AsyncServiceScope scope = fixture.Provider.CreateAsyncScope();
        var accounts = fixture.Get<Accounts.AccountService>(scope);
        await accounts.OpenAsync(customer.Id, "CUR", "EUR", 0m, BankFixture.Token);
        await accounts.OpenAsync(customer.Id, "SAV", "EUR", 0m, BankFixture.Token);
        Result<Customer> reviewed = await fixture.Get<CustomerService>(scope).ReviewRiskAsync(customer.Id, BankFixture.Token);
        Assert.Equal(RiskRating.Low, reviewed.Value!.Risk);
        Assert.True((await fixture.Get<CustomerService>(scope).ReviewRiskAsync(Guid.NewGuid(), BankFixture.Token)).HasError("customer.notFound"));
    }
}
