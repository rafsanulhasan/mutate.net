using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using MutateNet.Cli;
using MutateNet.Core;
using MutateNet.Testing;
using static Microsoft.Playwright.Assertions;

namespace MutateNet.Dashboard.Tests;

/// <summary>What a person does on the dashboard, in Chromium: on the server's connection and, at a later visit, in WebAssembly.</summary>
public sealed class DashboardBrowserTests(BrowserFixture browser) : IAsyncLifetime
{
    private const string Server = "Server", WebAssembly = "WebAssembly";
    private readonly ListeningDashboard _dashboard = new();
    private readonly ConcurrentQueue<string> _errors = [];
    private IBrowserContext _context = null!;
    private IPage _page = null!;

    public async ValueTask InitializeAsync()
    {
        await _dashboard.StartAsync();
        _context = await browser.Browser.NewContextAsync(new BrowserNewContextOptions { BaseURL = _dashboard.Address });
        _context.SetDefaultTimeout(20_000);
        SetDefaultExpectTimeout(20_000);
        _page = await NewPageAsync();
    }

    public async ValueTask DisposeAsync()
    {
        await _context.DisposeAsync();
        await _dashboard.DisposeAsync();
    }

    private static string Json(MutationReport report) => System.Text.Encoding.UTF8.GetString(ReportUploadDocument.ToUtf8Bytes(report, null));

    private async Task<IPage> NewPageAsync()
    {
        IPage page = await _context.NewPageAsync();
        page.PageError += (_, error) => _errors.Enqueue(error);
        page.Console += (_, message) =>
        {
            // A debug build looks for a development tool's settings, which only 'dotnet watch' has.
            if (message.Type == "error" && !message.Location.Contains("dotnet-browser-tools", StringComparison.Ordinal))
            {
                _errors.Enqueue($"{message.Text} ({message.Location})");
            }
        };
        return page;
    }

    /// <summary>Opens a page, a second time when that is what it takes until Blazor runs where the test wants it.</summary>
    private async Task OpenAsync(string address, string renderer)
    {
        ILocator main = _page.Locator("main");
        await _page.GotoAsync(address);
        await Expect(main).ToHaveAttributeAsync("data-renderer", new Regex($"{Server}|{WebAssembly}"));
        if (renderer == WebAssembly)
        {
            // The first visit downloads it behind the page, and Blazor notes when it is all there; the next one runs in it.
            await _page.WaitForFunctionAsync("() => Object.keys(localStorage).some(k => k.startsWith('blazor-resource-hash'))", null, new() { Timeout = 60_000 });
            await _page.GotoAsync(address);
            await Expect(main).ToHaveAttributeAsync("data-renderer", new Regex($"{Server}|{WebAssembly}"));
        }

        Assert.Equal(renderer, await main.GetAttributeAsync("data-renderer"));
    }

    private string WriteProject()
    {
        string folder = Directory.CreateDirectory(Path.Combine(_dashboard.Folder, "shop")).FullName;
        File.WriteAllText(Path.Combine(folder, "Calc.csproj"), "<Project />");
        File.WriteAllText(Path.Combine(folder, "Calc.cs"), "class Calc\n{\n    int Add(int a, int b) => a + b;\n}\n");
        File.WriteAllText(Path.Combine(folder, ReportImporter.FileName), Json(TestDashboard.Report(1, 1, "Calc.csproj")));
        return folder;
    }

    [Theory]
    [InlineData(Server)]
    [InlineData(WebAssembly)]
    public async Task A_folder_is_added_run_and_removed(string renderer)
    {
        await OpenAsync("/", renderer);
        await _page.GetByRole(AriaRole.Navigation).GetByRole(AriaRole.Link, new() { Name = "Add a project" }).ClickAsync();
        await _page.GetByLabel("A folder on the dashboard's machine").CheckAsync();
        await _page.GetByLabel("Folder", new() { Exact = true }).FillAsync(WriteProject());
        await _page.GetByLabel("Key").FillAsync("wrong");
        await _page.GetByRole(AriaRole.Button, new() { Name = "Add project" }).ClickAsync();
        await Expect(_page.GetByRole(AriaRole.Alert)).ToContainTextAsync("key");

        await _page.GetByLabel("Key").FillAsync(ListeningDashboard.Key);
        await _page.GetByRole(AriaRole.Button, new() { Name = "Add project" }).ClickAsync();
        await Expect(_page).ToHaveURLAsync(new Regex("/projects/shop$"));
        await Expect(_page.GetByText("1 report there")).ToBeVisibleAsync();
        await Expect(_page.Locator("table").First).ToContainTextAsync("50.0%");

        // The key is remembered until the page is closed.
        _dashboard.Mutate.Answer(new FakeAnswer { Output = "tested", FolderArgument = "--output", FileName = ReportImporter.FileName, FileText = Json(TestDashboard.Report(3, 1)) });
        await _page.GetByRole(AriaRole.Button, new() { Name = "Run mutation tests" }).ClickAsync();
        await Expect(_page.Locator("table").First).ToContainTextAsync("75.0%");
        await Expect(_page.GetByText("Output of the last run")).ToBeVisibleAsync();

        await _page.GetByRole(AriaRole.Button, new() { Name = "Remove…" }).ClickAsync();
        await _page.GetByRole(AriaRole.Button, new() { Name = "Remove with its reports" }).ClickAsync();
        await Expect(_page.GetByText("No reports yet").Or(_page.Locator(".empty")).First).ToBeVisibleAsync();
        await Expect(_page.GetByRole(AriaRole.Link, new() { Name = "shop" })).ToHaveCountAsync(0);
        Assert.NotEqual(renderer == WebAssembly ? Server : WebAssembly, await _page.Locator("main").GetAttributeAsync("data-renderer"));
        Assert.DoesNotContain(_errors, e => !e.Contains("401", StringComparison.Ordinal)); // the wrong key
    }

    [Theory]
    [InlineData(Server)]
    [InlineData(WebAssembly)]
    public async Task A_run_of_the_tool_is_watched_live(string renderer)
    {
        await OpenAsync("/", renderer);
        Mutant[] mutants = [.. TestDashboard.Report(3, 1).Projects[0].Files[0].Mutants];
        await using var reporter = new LiveReporter(
            new LiveRunStart("run1", "shop", "main", null, "1.0.0", DateTimeOffset.UtcNow),
            new SignalRLiveConnection(_dashboard.Address, ListeningDashboard.Key, LiveTransport.Auto), _errors.Enqueue, LiveTimes.Default with { Interval = TimeSpan.FromMilliseconds(50) });
        reporter.Phase("building");

        // It appears on the open page.
        ILocator card = _page.Locator("a.live");
        await Expect(card).ToContainTextAsync("Building");
        await card.ClickAsync();
        await Expect(_page.GetByText("No mutant tested yet.")).ToBeVisibleAsync();

        reporter.Phase("testing");
        reporter.Mutants(mutants);
        reporter.Report(new SchedulerProgress(1, 4, mutants[0]));
        await Expect(_page.GetByText("1 of 4 mutants tested")).ToBeVisibleAsync();
        for (int i = 1; i < 4; i++)
        {
            reporter.Report(new SchedulerProgress(i + 1, 4, mutants[i]));
        }

        await Expect(_page.Locator("tbody tr")).ToHaveCountAsync(4);
        await Expect(_page.Locator("tbody tr").First).ToContainTextAsync("Survived");
        await _page.GetByRole(AriaRole.Button, new() { Name = "Survivors" }).ClickAsync();
        await Expect(_page.Locator("tbody tr")).ToHaveCountAsync(1);

        await reporter.EndAsync(0);
        await Expect(_page.GetByText("Finished")).ToBeVisibleAsync();
        await Expect(_page.GetByRole(AriaRole.Link, new() { Name = "Open the report" })).ToHaveAttributeAsync("href", "reports/shop/main");
        Assert.Empty(_errors);
    }

    private async Task SignInAsync(string key)
    {
        await _page.GetByLabel("Key").FillAsync(key);
        await _page.GetByRole(AriaRole.Button, new() { Name = "Sign in" }).ClickAsync();
    }

    [Theory]
    [InlineData(Server)]
    [InlineData(WebAssembly)]
    public async Task Reading_takes_a_sign_in_when_the_dashboard_has_a_read_key(string renderer)
    {
        _dashboard.Settings["Dashboard:ReadKeys"] = "read-secret";
        await _dashboard.RestartAsync();
        _dashboard.Services.GetRequiredService<LiveRuns>().Start(new LiveRunStart("run1", "shop", "main", null, "1.0.0", DateTimeOffset.UtcNow), "a");

        await _page.GotoAsync("/live/run1");
        await Expect(_page).ToHaveURLAsync(new Regex("/sign-in\\?return=%2Flive%2Frun1$"));
        await SignInAsync("wrong");
        await Expect(_page.GetByRole(AriaRole.Alert)).ToContainTextAsync("may not read");
        await SignInAsync("read-secret");
        await Expect(_page).ToHaveURLAsync(new Regex("/live/run1$"));

        // Everything works as before, news included.
        await OpenAsync("/live", renderer);
        await Expect(_page.Locator("a.live")).ToContainTextAsync("shop");
        _dashboard.Services.GetRequiredService<LiveRuns>().Start(new LiveRunStart("run2", "bank", "main", null, "1.0.0", DateTimeOffset.UtcNow), "b");
        await Expect(_page.Locator("a.live")).ToHaveCountAsync(2);

        await _page.GetByRole(AriaRole.Button, new() { Name = "Sign out" }).ClickAsync();
        await Expect(_page.GetByRole(AriaRole.Heading, new() { Name = "Sign in" })).ToBeVisibleAsync();
        await _page.GotoAsync("/live");
        await Expect(_page).ToHaveURLAsync(new Regex("/sign-in"));
        Assert.DoesNotContain(_errors, e => !e.Contains("401", StringComparison.Ordinal)); // the wrong key
    }

    [Theory]
    [InlineData(Server)]
    [InlineData(WebAssembly)]
    public async Task An_open_page_asks_for_a_sign_in_when_its_key_is_gone(string renderer)
    {
        _dashboard.Settings["Dashboard:ReadKeys"] = "one";
        await _dashboard.RestartAsync();
        await _page.GotoAsync("/live");
        await SignInAsync("one");
        await OpenAsync("/live", renderer);
        await Expect(_page.Locator(".empty")).ToBeVisibleAsync();

        _dashboard.Settings["Dashboard:ReadKeys"] = "two";
        await _dashboard.RestartAsync();
        if (renderer == Server)
        {
            // The connection that the page lives on is refused; the page says so and stays until it is loaded again.
            await Expect(_page.GetByText("Rejoin failed")).ToBeVisibleAsync();
            await _page.ReloadAsync();
        }

        await Expect(_page).ToHaveURLAsync(new Regex("/sign-in\\?return=%2Flive$"));
        await SignInAsync("two");
        await Expect(_page.Locator(".empty")).ToBeVisibleAsync();
    }

    [Fact]
    public async Task A_page_catches_up_after_the_dashboard_restarted()
    {
        await OpenAsync("/live", WebAssembly);
        await Expect(_page.Locator(".empty")).ToBeVisibleAsync();

        await _dashboard.RestartAsync(services =>
            services.GetRequiredService<LiveRuns>().Start(new LiveRunStart("run1", "shop", "main", null, "1.0.0", DateTimeOffset.UtcNow), "a"));

        await Expect(_page.Locator("a.live")).ToContainTextAsync("shop");
    }

    [Fact]
    public async Task A_report_opens_with_its_source_history_and_badge()
    {
        IDashboardData data = _dashboard.Services.GetRequiredService<IDashboardData>();
        Assert.Null((await data.AddAsync(ListeningDashboard.Key, new NewProject(null, WriteProject(), null, null, null, null))).Error);
        await OpenAsync("/projects/shop", Server);
        await Expect(_page.GetByText("1 report there")).ToBeVisibleAsync();
        ILocator badge = _page.Locator("img");
        await Expect(badge.First).ToBeVisibleAsync();
        Assert.True(await badge.First.EvaluateAsync<bool>("i => i.complete && i.naturalWidth > 0"));

        await _page.Locator("table a").First.ClickAsync();
        await _page.GotoAsync("/reports/shop/local");
        await Expect(_page.FrameLocator("iframe.report").GetByText("Add(int a, int b)").First).ToBeVisibleAsync();
        await _page.GoBackAsync();
        await Expect(_page.GetByRole(AriaRole.Heading, new() { Name = "shop" })).ToBeVisibleAsync();
        Assert.Empty(_errors);
    }

    [Fact]
    public async Task A_wrong_address_says_so_with_a_way_back()
    {
        IResponse? response = await _page.GotoAsync("/projects/none");
        Assert.Equal(404, response!.Status);
        await Expect(_page.GetByRole(AriaRole.Heading, new() { Name = "Not found" })).ToBeVisibleAsync();
        await _page.GetByRole(AriaRole.Link, new() { Name = "Projects", Exact = true }).First.ClickAsync();
        await Expect(_page.Locator("main")).ToContainTextAsync("report");
    }
}
