using System.Net;
using System.Net.Http.Json;
using Bank.Contracts;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Bank.Api.Tests;

/// <summary>The endpoints over HTTP, on the in-memory infrastructure.</summary>
public sealed class ApiTests(ApiTests.Api api) : IClassFixture<ApiTests.Api>
{
    public sealed class Api : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder) => builder.UseEnvironment("Testing");
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private readonly HttpClient _client = api.CreateClient();

    [Fact]
    public async Task A_customer_opens_accounts_and_moves_money()
    {
        CustomerDetails customer = await CustomerAsync("Retail");
        Assert.Equal(("Alex", "Low", "Retail"), (customer.Name, customer.Risk, customer.Segment));
        Assert.Contains(customer, await GetAsync<IReadOnlyList<CustomerDetails>>("/api/customers"));
        AccountDetails from = await AccountAsync(customer, "EUR", 100m);
        AccountDetails to = await AccountAsync(customer, "USD", 0m);
        Assert.Equal((100m, "Open"), (from.Balance, from.Status));

        TransferDetails transfer = await PostAsync<TransferDetails>("/api/transfers", new NewTransfer(from.Id, to.Id, 46m, "rent", false));

        Assert.Equal((48m, 50m, 2m), (transfer.Debited, transfer.Credited, transfer.Fee));
        IReadOnlyList<AccountDetails> held = await GetAsync<IReadOnlyList<AccountDetails>>($"/api/customers/{customer.Id}/accounts");
        Assert.Equal([52m, 50m], held.Select(a => a.Balance));
    }

    [Fact]
    public async Task Broken_rules_are_unprocessable_and_unknown_things_not_found()
    {
        CustomerDetails customer = await CustomerAsync("Premier");
        AccountDetails account = await AccountAsync(customer, "EUR", 1m);
        await ProblemAsync("/api/transfers", new NewTransfer(account.Id, account.Id, 1m, "x", false), HttpStatusCode.UnprocessableEntity, "transfer.sameAccount");
        await ProblemAsync("/api/transfers", new NewTransfer(account.Id, Guid.NewGuid(), 1m, "x", false), HttpStatusCode.NotFound, "account.notFound");
        await ProblemAsync("/api/customers", new NewCustomer("A", new DateOnly(1985, 3, 1), "NL", "Royal", 1m), HttpStatusCode.UnprocessableEntity, "segment.unknown");
    }

    [Theory]
    [InlineData("mortgage", 100000, 240)]
    [InlineData("personal", 5000, 36)]
    [InlineData("car", 9000, 48)]
    public async Task Loans_are_quoted(string product, int amount, int months)
    {
        CustomerDetails customer = await CustomerAsync("Retail");
        LoanOffer offer = await PostAsync<LoanOffer>($"/api/loans/{product}/quote", new LoanApplication(customer.Id, amount, months, "EUR"));
        Assert.Equal((amount, months, "Silver", false), (offer.Amount, offer.TermMonths, offer.Tier, offer.ManualReview));
        Assert.InRange(offer.MonthlyPayment * months, amount, amount * 2);
    }

    [Fact]
    public async Task Rates_are_quoted_for_known_currencies()
    {
        Assert.Equal(0.92m, await GetAsync<decimal>("/api/rates/USD/EUR"));
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync("/api/rates/USD/XYZ", Token)).StatusCode);
    }

    [Fact]
    public async Task The_operations_page_is_served() =>
        Assert.Contains("Account operations", await _client.GetStringAsync("/operations", Token), StringComparison.Ordinal);

    private Task<CustomerDetails> CustomerAsync(string segment) =>
        PostAsync<CustomerDetails>("/api/customers", new NewCustomer("Alex", new DateOnly(1985, 3, 1), "NL", segment, 4000m));

    private Task<AccountDetails> AccountAsync(CustomerDetails customer, string currency, decimal deposit) =>
        PostAsync<AccountDetails>("/api/accounts", new NewAccount(customer.Id, currency, deposit));

    private async Task<T> GetAsync<T>(string path) => (await _client.GetFromJsonAsync<T>(path, Token))!;

    private async Task<T> PostAsync<T>(string path, object body)
    {
        HttpResponseMessage response = await _client.PostAsJsonAsync(path, body, Token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<T>(Token))!;
    }

    private async Task ProblemAsync(string path, object body, HttpStatusCode status, string code)
    {
        HttpResponseMessage response = await _client.PostAsJsonAsync(path, body, Token);
        Assert.Equal(status, response.StatusCode);
        Assert.Equal(code, Assert.Single((await response.Content.ReadFromJsonAsync<IReadOnlyList<Problem>>(Token))!).Code);
    }
}
