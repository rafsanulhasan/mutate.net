using Microsoft.Playwright;

[assembly: AssemblyFixture(typeof(MutateNet.Dashboard.Tests.BrowserFixture))]

namespace MutateNet.Dashboard.Tests;

/// <summary>One browser for all tests; each test has its own profile in it.</summary>
public sealed class BrowserFixture : IAsyncLifetime
{
    private IPlaywright _playwright = null!;

    public IBrowser Browser { get; private set; } = null!;

    public async ValueTask InitializeAsync()
    {
        string? browser = Environment.GetEnvironmentVariable("MUTATE_BROWSER");
        if (browser is null && Microsoft.Playwright.Program.Main(["install", "--only-shell", "chromium"]) is not 0 and int exitCode)
        {
            throw new InvalidOperationException($"Playwright could not install its browser (exit code {exitCode}). Set MUTATE_BROWSER to the path of a Chromium or Chrome.");
        }

        _playwright = await Playwright.CreateAsync();
        Browser = await _playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions { ExecutablePath = browser });
    }

    public async ValueTask DisposeAsync()
    {
        if (Browser is not null)
        {
            await Browser.DisposeAsync();
        }

        _playwright?.Dispose();
    }
}
