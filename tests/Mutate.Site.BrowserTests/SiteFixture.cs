using Microsoft.Playwright;

[assembly: AssemblyFixture(typeof(MutateNet.Site.Tests.SiteFixture))]

namespace MutateNet.Site.Tests;

/// <summary>The site of this repository, built once, and one browser. Each test opens a page with a profile of its own.</summary>
public sealed class SiteFixture : IAsyncLifetime
{
    public const string Address = "https://rafsanulhasan.github.io/mutate.net/";

    private readonly string _folder = Path.Combine(Directory.CreateTempSubdirectory("mutate-site-browser-").FullName, "site");
    private IPlaywright _playwright = null!;
    private IBrowser _browser = null!;

    /// <summary>The addresses of all pages, relative to <see cref="Address"/>.</summary>
    public IReadOnlyList<string> Pages { get; private set; } = [];

    public async ValueTask InitializeAsync()
    {
        using StringWriter output = new();
        SiteApp.Run([_folder], AppContext.BaseDirectory, output, output).ShouldBe(0, output.ToString());
        Pages = [.. Directory.EnumerateFiles(_folder, "*.html", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(_folder, f).Replace('\\', '/')).Order(StringComparer.Ordinal)];

        string? browser = Environment.GetEnvironmentVariable("MUTATE_BROWSER");
        if (browser is null && Microsoft.Playwright.Program.Main(["install", "--only-shell", "chromium"]) is not 0 and int exitCode)
        {
            throw new InvalidOperationException($"Playwright could not install its browser (exit code {exitCode}). Set MUTATE_BROWSER to the path of a Chromium or Chrome.");
        }

        _playwright = await Playwright.CreateAsync();
        _browser = await _playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions { ExecutablePath = browser });
    }

    /// <summary>A page whose errors, from scripts or missing files, are in <paramref name="errors"/>.</summary>
    public async Task<IPage> OpenAsync(string path, BrowserNewContextOptions? options = null, List<string>? errors = null)
    {
        IBrowserContext context = await _browser.NewContextAsync(options);
        await context.RouteAsync("**/*", AnswerAsync);
        IPage page = await context.NewPageAsync();
        page.PageError += (_, error) => errors?.Add(error);
        page.Console += (_, message) =>
        {
            if (message.Type == "error")
            {
                errors?.Add($"{page.Url}: {message.Text}");
            }
        };
        await page.GotoAsync(Address + path);
        return page;
    }

    public async ValueTask DisposeAsync()
    {
        if (_browser is not null)
        {
            await _browser.DisposeAsync();
        }

        _playwright?.Dispose();
        Directory.Delete(Path.GetDirectoryName(_folder)!, recursive: true);
    }

    /// <summary>Answers as GitHub Pages does: the file, or 404.html. Nothing goes to the internet.</summary>
    private async Task AnswerAsync(IRoute route)
    {
        if (!route.Request.Url.StartsWith(Address, StringComparison.Ordinal))
        {
            await route.AbortAsync();
            return;
        }

        string path = new Uri(route.Request.Url).AbsolutePath["/mutate.net/".Length..];
        string file = Path.Combine(_folder, path.Length == 0 || path.EndsWith('/') ? path + "index.html" : path);
        bool found = File.Exists(file);
        await route.FulfillAsync(new RouteFulfillOptions { Status = found ? 200 : 404, Path = found ? file : Path.Combine(_folder, "404.html") });
    }
}
