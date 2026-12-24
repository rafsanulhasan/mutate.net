using Microsoft.AspNetCore.Mvc.Testing;

namespace Calculator.PlaywrightTests;

/// <summary>The app on a real port of this process, and one browser for all tests of a class.</summary>
public sealed class Browser : IAsyncLifetime
{
    private readonly WebApplicationFactory<Program> _app = new();
    private IPlaywright _playwright = null!;
    private IBrowser _browser = null!;

    public async ValueTask InitializeAsync()
    {
        _app.UseKestrel(0);
        _app.StartServer();
        _playwright = await Playwright.CreateAsync();
        _browser = await _playwright.Chromium.LaunchAsync();
    }

    /// <summary>A page with cookies and a calculator of its own.</summary>
    public Task<IPage> NewPageAsync() => _browser.NewPageAsync(new() { BaseURL = _app.ClientOptions.BaseAddress.ToString() });

    public async ValueTask DisposeAsync()
    {
        await _browser.DisposeAsync();
        _playwright.Dispose();
        await _app.DisposeAsync();
    }
}
