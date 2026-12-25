using System.Net;
using System.Text.RegularExpressions;
using Bank.Application.Accounts;
using Bank.Application.Customers;
using Bank.Domain;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Bank.BackOffice.Tests;

/// <summary>The pages of the back office over HTTP, in the bank's own host. Each test has a bank of its own.</summary>
public sealed partial class PageTests : IDisposable
{
    private readonly WebApplicationFactory<Program> _bank = new WebApplicationFactory<Program>().WithWebHostBuilder(b => b.UseEnvironment("Testing"));
    private readonly HttpClient _client;

    public PageTests() => _client = _bank.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        _client.Dispose();
        _bank.Dispose();
    }

    [Fact]
    public async Task The_list_shows_every_customer_by_name()
    {
        Customer sam = await RegisterAsync("Sam <b>Sample</b>", Segment.Premier, 9000m);
        await RegisterAsync("Alex", Segment.Business, 60000m);

        string html = await _client.GetStringAsync("/backoffice/customers", Token);

        Assert.Contains("<title>Customers - Back office</title>", html, StringComparison.Ordinal);
        Assert.Contains("2 of 2 customers", html, StringComparison.Ordinal);
        Assert.Contains($"<a href=\"/backoffice/customers/{sam.Id}\">Sam &lt;b&gt;Sample&lt;/b&gt;</a>", html, StringComparison.Ordinal);
        Assert.Contains("<span class=\"risk alert\">High</span>", html, StringComparison.Ordinal);
        Assert.Contains("<span class=\"risk calm\">Low</span>", html, StringComparison.Ordinal);
        Assert.True(html.IndexOf("Alex", StringComparison.Ordinal) < html.IndexOf("Sam", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_search_keeps_the_names_that_match()
    {
        await RegisterAsync("Alex", Segment.Retail, 100m);
        await RegisterAsync("Sam", Segment.Retail, 100m);

        string found = await _client.GetStringAsync("/backoffice/customers?search=ALE", Token);
        Assert.Contains("1 of 2 customers", found, StringComparison.Ordinal);
        Assert.Contains("value=\"ALE\"", found, StringComparison.Ordinal);
        Assert.Contains("No customer found.", await _client.GetStringAsync("/backoffice/customers?search=x9", Token), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_new_customer_is_registered_and_shown()
    {
        HttpResponseMessage answer = await PostAsync("/backoffice/customers/register", Form("Kim", "BE"));

        Assert.Equal(HttpStatusCode.Redirect, answer.StatusCode);
        string html = await _client.GetStringAsync(answer.Headers.Location, Token);
        Assert.Contains("<h1>Kim</h1>", html, StringComparison.Ordinal);
        Assert.Contains("Kim is registered.", html, StringComparison.Ordinal);
        Assert.Contains("BE, Business", html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("", "NL", "The Name field is required.")]
    [InlineData("Kim", "XX", "The bank does not serve this country.")]
    public async Task Mistakes_come_back_on_the_form(string name, string country, string message)
    {
        HttpResponseMessage answer = await PostAsync("/backoffice/customers/register", Form(name, country));

        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        string html = await answer.Content.ReadAsStringAsync(Token);
        Assert.Contains(message, html, StringComparison.Ordinal);
        Assert.Contains($"value=\"{country}\"", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_customer_has_accounts_and_can_be_reviewed()
    {
        Customer customer = await RegisterAsync("Lee", Segment.Business, 100m);
        foreach (string currency in new[] { "EUR", "USD" })
        {
            await using AsyncServiceScope scope = _bank.Services.CreateAsyncScope();
            AccountService accounts = scope.ServiceProvider.GetRequiredService<AccountService>();
            Account account = (await accounts.OpenAsync(customer.Id, "CUR", currency, cancellationToken: Token)).Value!;
            await accounts.DepositAsync(account.Id, 1234.5m, "salary", Token);
        }

        string address = $"/backoffice/customers/{customer.Id}";
        Assert.Contains("CUR 1,234.50 EUR", await _client.GetStringAsync(address, Token), StringComparison.Ordinal);

        HttpResponseMessage reviewed = await PostAsync(address, []);

        Assert.Equal(address, reviewed.Headers.Location?.OriginalString);
        Assert.Contains("The risk is Low.", await _client.GetStringAsync(address, Token), StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_unknown_customer_is_not_found() =>
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync($"/backoffice/customers/{Guid.NewGuid()}", Token)).StatusCode);

    private static Dictionary<string, string> Form(string name, string country) => new()
    {
        ["Input.Name"] = name,
        ["Input.DateOfBirth"] = "1985-03-01",
        ["Input.Country"] = country,
        ["Input.Segment"] = "Business",
        ["Input.MonthlyIncome"] = "4000",
    };

    private async Task<Customer> RegisterAsync(string name, Segment segment, decimal income)
    {
        await using AsyncServiceScope scope = _bank.Services.CreateAsyncScope();
        CustomerService service = scope.ServiceProvider.GetRequiredService<CustomerService>();
        return (await service.RegisterAsync(new RegisterCustomer(name, new DateOnly(1985, 3, 1), "NL", segment, income), Token)).Value!;
    }

    /// <summary>Opens the page and posts its form, to the address and with the antiforgery token the form has.</summary>
    private async Task<HttpResponseMessage> PostAsync(string address, Dictionary<string, string> values)
    {
        string page = await _client.GetStringAsync(address, Token);
        Match action = FormAction().Match(page);
        values["__RequestVerificationToken"] = AntiforgeryToken().Match(page).Groups[1].Value;
        return await _client.PostAsync(action.Success ? action.Groups[1].Value : address, new FormUrlEncodedContent(values), Token);
    }

    [GeneratedRegex("<form method=\"post\" action=\"([^\"]+)\"")]
    private static partial Regex FormAction();

    [GeneratedRegex("name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"")]
    private static partial Regex AntiforgeryToken();
}
