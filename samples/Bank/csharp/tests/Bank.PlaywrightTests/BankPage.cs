using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Logging;

namespace Bank.PlaywrightTests;

/// <summary>The bank on a real port of this process, and one browser for all tests of a class.</summary>
public sealed class BankBrowser : IAsyncLifetime
{
    private sealed class Api : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder) =>
            builder.UseEnvironment("Testing").UseStaticWebAssets().ConfigureLogging(l => l.SetMinimumLevel(LogLevel.Warning));
    }

    private readonly Api _api = new();
    private IPlaywright _playwright = null!;
    private IBrowser _browser = null!;

    public async ValueTask InitializeAsync()
    {
        _api.UseKestrel(0);
        _api.StartServer();
        _playwright = await Playwright.CreateAsync();
        _browser = await _playwright.Chromium.LaunchAsync();
    }

    public Task<IPage> NewPageAsync() => _browser.NewPageAsync(new() { BaseURL = _api.ClientOptions.BaseAddress.ToString() });

    public async ValueTask DisposeAsync()
    {
        await _browser.DisposeAsync();
        _playwright.Dispose();
        await _api.DisposeAsync();
    }
}

/// <summary>The operations page as a clerk uses it, and the API to prepare a customer of the test's own.</summary>
public sealed class OperationsPage(IPage page)
{
    public ILocator Customer => page.GetByLabel("Customer");

    public ILocator Account => page.GetByRole(AriaRole.Row).Filter(new() { HasText = "CUR" });

    public ILocator Message => page.GetByRole(AriaRole.Status);

    public ILocator Error => page.GetByRole(AriaRole.Alert);

    public ILocator Button(string name) => page.GetByRole(AriaRole.Button, new() { Name = name, Exact = true });

    /// <summary>Registers a customer with one account and chooses them on the page.</summary>
    public async Task OpenForAsync(string name, decimal deposit)
    {
        JsonElement customer = await PostAsync("/api/customers", new { name, dateOfBirth = "1985-03-01", country = "NL", segment = "Retail", monthlyIncome = 4000 });
        await PostAsync("/api/accounts", new { customerId = customer.GetProperty("id").GetGuid(), currency = "EUR", deposit });
        await page.GotoAsync("/operations", new() { WaitUntil = WaitUntilState.NetworkIdle });
        await Customer.SelectOptionAsync(new SelectOptionValue { Label = name });
    }

    public async Task BookAsync(string amount, string description, bool withdraw = false)
    {
        await page.GetByLabel("Amount").FillAsync(amount);
        await page.GetByLabel("Description").FillAsync(description);
        await page.GetByLabel("Withdrawal").SetCheckedAsync(withdraw);
        await Button(withdraw ? "Withdraw" : "Deposit").ClickAsync();
    }

    private async Task<JsonElement> PostAsync(string path, object body)
    {
        IAPIResponse response = await page.APIRequest.PostAsync(path, new() { DataObject = body });
        await Expect(response).ToBeOKAsync();
        return (await response.JsonAsync())!.Value;
    }
}
