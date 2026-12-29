using System.Globalization;
using Bank.Application.Accounts;

namespace Bank.Application.Tests.Journeys;

/// <summary>
/// Every product from the first request to month end, through validator, policy, calculator, service, mapper, ledger
/// and notifications together. The unit tests check each part on its own and leave mutants alive that only show when
/// the parts meet: a message nobody reads, a limit that is off by one, a fee that never reaches the ledger.
/// </summary>
public sealed class ProductJourneyTests : IAsyncLifetime
{
    private static readonly DateOnly June = new(2026, 6, 30);
    private static readonly DateOnly July2028 = new(2028, 7, 31);

    private readonly EmptyBankFixture _bank = new();
    private AsyncServiceScope _scope;

    public async ValueTask InitializeAsync()
    {
        await _bank.InitializeAsync();
        _scope = _bank.Provider.CreateAsyncScope();
    }

    public async ValueTask DisposeAsync()
    {
        await _scope.DisposeAsync();
        await _bank.DisposeAsync();
    }

    public static TheoryData<string> Products => [.. DependencyInjection.ProductCodes];

    private Product Desk(string code) => Product.For(code, _scope.ServiceProvider);

    private static int Term(string code) => code switch
    {
        "TER11" or "PER12" or "CAR7" or "CRE10" => 36,
        "MOR8" => 66,
        _ => 0,
    };

    private async Task<ProductContract> OpenAsync(string code, Customer customer, decimal amount)
    {
        Result<ProductContract> opened = await Desk(code).OpenAsync(new ProductRequest(customer.Id, amount, Term(code), "EUR"));
        Assert.True(opened.IsSuccess, string.Join(", ", opened.Errors.Select(e => e.Code)));
        return opened.Value!;
    }

    [Theory]
    [InlineData("SAV7", 1000000, 0, 0)]
    [InlineData("CHE8", 250000, 0, 0)]
    [InlineData("TER11", 2000000, 3, 120)]
    [InlineData("REW7", 100000, 0, 0)]
    [InlineData("MOR8", 1500000, 60, 360)]
    [InlineData("PER12", 75000, 6, 96)]
    [InlineData("CAR7", 120000, 12, 84)]
    [InlineData("CRE10", 25000, 1, 36)]
    [InlineData("PAY8", 500000, 0, 0)]
    [InlineData("FRA5", 10000000, 0, 0)]
    [InlineData("FOR15", 1000000, 0, 0)]
    [InlineData("COM10", 10000000, 0, 0)]
    public async Task A_request_over_the_limits_is_told_every_reason(string code, int maxAmount, int minTerm, int maxTerm)
    {
        Product desk = Desk(code);
        Result<ProductContract> over = await desk.OpenAsync(new ProductRequest(Guid.Empty, maxAmount + 0.01m, maxTerm + 1, "XYZ", new string('x', 201)));
        Assert.Equal(
            [
                "customer.required: A customer is required.",
                $"amount.max: The amount may not exceed {maxAmount}.",
                $"term.range: The term must be {minTerm} to {maxTerm} months.",
                "currency.unsupported: The currency is not supported.",
                "purpose.length: The purpose is too long.",
            ],
            over.Errors.Select(e => $"{e.Code}: {e.Message}"));
        Result<ProductContract> under = await desk.OpenAsync(new ProductRequest(Guid.NewGuid(), 0m, minTerm - 1, "EUR"));
        Assert.Equal(["The amount must be positive.", $"The term must be {minTerm} to {maxTerm} months."], under.Errors.Select(e => e.Message));

        // The limits themselves are allowed; what is wrong here is only the customer.
        foreach (int term in new[] { minTerm, maxTerm })
        {
            Result<ProductContract> atLimit = await desk.OpenAsync(new ProductRequest(Guid.NewGuid(), maxAmount, term, "EUR", new string('x', 200)));
            Assert.Equal(["customer.notFound: customer was not found."], atLimit.Errors.Select(e => $"{e.Code}: {e.Message}"));
        }
    }

    [Theory]
    [MemberData(nameof(Products))]
    public async Task Customers_the_product_is_not_for_are_told_why(string code)
    {
        Customer abroad = await _bank.NewCustomerAsync(country: "PT");
        var request = new ProductRequest(abroad.Id, 1000m, Term(code), "EUR");
        Assert.Equal([new Error("customer.notEligible", "The customer may not hold this product.")], (await Desk(code).OpenAsync(request)).Errors);

        Customer highRisk = await _bank.NewCustomerAsync(segment: Segment.Business, income: 60000m);
        Assert.Equal(RiskRating.High, highRisk.Risk);
        request = request with { CustomerId = highRisk.Id };
        Assert.Equal([new Error("review.required", "The request needs a manual review.")], (await Desk(code).OpenAsync(request)).Errors);
        Assert.Equal(0m, await Desk(code).PortfolioAsync());
    }

    [Theory]
    [InlineData("SAV7", "10,000.00 | 2.03 % | silver | open-ended | active")]
    [InlineData("CHE8", "10,000.00 | 0.28 % | silver | open-ended | active")]
    [InlineData("TER11", "10,000.00 | 3.13 % | silver | 3 years | active")]
    [InlineData("REW7", "10,000.00 | 0.98 % | silver | open-ended | active")]
    [InlineData("MOR8", "10,000.00 | 3.40 % | silver | 5 years 6 months | active")]
    [InlineData("PER12", "10,000.00 | 6.40 % | silver | 3 years | active")]
    [InlineData("CAR7", "10,000.00 | 5.00 % | silver | 3 years | active")]
    [InlineData("CRE10", "10,000.00 | 14.90 % | silver | 3 years | active")]
    public async Task A_contract_is_shown_and_announced(string code, string expected)
    {
        Customer customer = await _bank.NewCustomerAsync(income: 9000m);
        ProductContract contract = await OpenAsync(code, customer, 10000m);
        string reference = $"{code}-{contract.Id.ToString()[..8].ToUpperInvariant()}";
        Assert.Equal([$"{reference} | {expected}"], Desk(code).Show([contract], contract.StartsOn));

        var sent = Assert.Single(_bank.Notifications.Sent);
        string rate = expected.Split(" | ")[1];
        Assert.Equal(new Dictionary<string, string> { ["amount"] = "10000.00", ["rate"] = rate, ["tier"] = "Silver" }, sent.Values);
    }

    [Theory]
    [MemberData(nameof(Products))]
    public async Task The_portfolio_adds_up_contracts_and_tiers(string code)
    {
        Customer retail = await _bank.NewCustomerAsync(income: 9000m);
        Customer premier = await _bank.NewCustomerAsync(segment: Segment.Premier, income: 9000m);
        ProductContract small = await OpenAsync(code, retail, 600m);
        ProductContract other = await OpenAsync(code, retail, 700m);
        ProductContract silver = await OpenAsync(code, premier, 800m);
        Assert.Equal(2100m, await Desk(code).PortfolioAsync());
        Assert.Equal([new(ProductTier.Bronze, 2), new(ProductTier.Silver, 1)], await Desk(code).TierMixAsync());
        Assert.Equal(["800.00", "700.00", "600.00"], Desk(code).Show([small, silver, other], small.StartsOn).Select(v => v.Split(" | ")[1]));
        Assert.EndsWith("pending", Desk(code).Show([small], small.StartsOn.AddDays(-1))[0], StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(Products))]
    public async Task Month_end_passes_over_frozen_accounts(string code)
    {
        Customer customer = await _bank.NewCustomerAsync(income: 9000m);
        ProductContract frozen = await OpenAsync(code, customer, 1000m);
        ProductContract open = await OpenAsync(code, customer, 1000m);

        // Month end goes by start date: the frozen account has to come first to show that the next one still has its turn.
        IContractRepository contracts = _scope.ServiceProvider.GetServices<IContractRepository>().Single(c => c.Product == code);
        await contracts.AddAsync(frozen with { StartsOn = frozen.StartsOn.AddDays(-1) }, BankFixture.Token);
        IAccountRepository accounts = _scope.ServiceProvider.GetRequiredService<IAccountRepository>();
        (await accounts.GetAsync(frozen.AccountId, BankFixture.Token))!.Freeze();
        int before = (await StatementAsync(frozen)).Length;

        MonthEndResult result = await Desk(code).MonthEndAsync(June);

        Assert.Equal((code, 1), (result.Product, result.Contracts));
        Assert.Equal(before, (await StatementAsync(frozen)).Length);
        Assert.Equal((await accounts.GetAsync(open.AccountId, BankFixture.Token))!.Balance, (await EntriesAsync(open)).Sum(e => e.SignedAmount));
    }

    [Theory]
    [InlineData("SAV7", "Cash -400.00, Monthly fee -4.00, Monthly fee -4.00, Monthly interest 0.75, Monthly interest 0.87, Opening deposit 1000.00; 0.75/4.00, 0.87/4.00")]
    [InlineData("CHE8", "Cash -400.00, Monthly interest 0.05, Monthly interest 0.18, Opening deposit 1000.00; 0.05/0.00, 0.18/0.00")]
    [InlineData("TER11", "Cash -400.00, Monthly fee -5.00, Monthly fee -5.00, Monthly interest 1.25, Monthly interest 1.37, Opening deposit 1000.00; 1.25/5.00, 1.37/5.00")]
    [InlineData("REW7", "Cash -400.00, Monthly interest 0.25, Monthly interest 0.38, Opening deposit 1000.00; 0.25/0.00, 0.38/0.00")]
    [InlineData("MOR8", "Instalment received 16.86, Instalment received 16.86, Loan disbursement -1000.00, Loan interest -3.21, Loan interest -3.25; 16.86/3.25, 16.86/3.21")]
    [InlineData("PER12", "Instalment received 30.83, Instalment received 30.83, Loan disbursement -1000.00, Loan interest -5.61, Loan interest -5.75; 30.83/5.75, 30.83/5.61")]
    [InlineData("CAR7", "Instalment received 30.20, Instalment received 30.20, Loan disbursement -1000.00, Loan interest -4.47, Loan interest -4.58; 30.20/4.58, 30.20/4.47")]
    [InlineData("CRE10", "Instalment received 34.86, Instalment received 34.86, Loan disbursement -1000.00, Loan interest -12.55, Loan interest -12.83; 34.86/12.83, 34.86/12.55")]
    [InlineData("PAY8", "Cash -400.00, Funding 1000.00, Monthly service charge -0.60, Monthly service charge -0.60, Set-up charge -1.50; 0.00/0.60, 0.00/0.60")]
    [InlineData("FRA5", "Cash -400.00, Funding 1000.00; 0.00/0.00, 0.00/0.00")]
    [InlineData("FOR15", "Cash -400.00, Funding 1000.00, Monthly service charge -1.60, Monthly service charge -1.60, Set-up charge -4.00; 0.00/1.60, 0.00/1.60")]
    [InlineData("COM10", "Cash -400.00, Funding 1000.00, Monthly service charge -0.40, Monthly service charge -0.40, Set-up charge -1.00; 0.00/0.40, 0.00/0.40")]
    public async Task The_ledger_tells_the_whole_story(string code, string expected)
    {
        Customer customer = await _bank.NewCustomerAsync(income: 9000m);
        ProductContract contract = await OpenAsync(code, customer, 1000m);
        await _scope.ServiceProvider.GetRequiredService<AccountService>().WithdrawAsync(contract.AccountId, 400m, "Cash", BankFixture.Token);
        MonthEndResult first = await Desk(code).MonthEndAsync(June);
        MonthEndResult later = await Desk(code).MonthEndAsync(July2028);

        string totals = string.Create(CultureInfo.InvariantCulture, $"{first.Credited:F2}/{first.Charged:F2}, {later.Credited:F2}/{later.Charged:F2}");
        Assert.Equal(expected, $"{string.Join(", ", await StatementAsync(contract))}; {totals}");
    }

    private async Task<string[]> StatementAsync(ProductContract contract) =>
        [.. (await EntriesAsync(contract)).Select(e => string.Create(CultureInfo.InvariantCulture, $"{e.Description} {e.SignedAmount:F2}")).Order(StringComparer.Ordinal)];

    private Task<IReadOnlyList<LedgerEntry>> EntriesAsync(ProductContract contract) =>
        _scope.ServiceProvider.GetRequiredService<ILedger>().ForAccountAsync(contract.AccountId, BankFixture.Token);
}
