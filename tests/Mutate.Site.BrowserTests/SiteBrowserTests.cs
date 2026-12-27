using System.Text.RegularExpressions;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace MutateNet.Site.Tests;

public sealed partial class SiteBrowserTests(SiteFixture site)
{
    [Theory]
    [InlineData(360, ColorScheme.Light)]
    [InlineData(1360, ColorScheme.Dark)]
    public async Task Every_page_loads_without_an_error_and_fits_the_screen(int width, ColorScheme colours)
    {
        List<string> problems = [];
        IPage page = await site.OpenAsync("", new BrowserNewContextOptions { ViewportSize = new ViewportSize { Width = width, Height = 800 }, ColorScheme = colours }, problems);
        foreach (string path in site.Pages.Where(p => !p.StartsWith("assets/", StringComparison.Ordinal)))
        {
            await page.GotoAsync(SiteFixture.Address + path);
            await Expect(page.Locator("h1")).ToHaveCountAsync(1);
            int wide = await page.EvaluateAsync<int>("document.documentElement.scrollWidth");
            if (wide > width)
            {
                problems.Add($"{path} is {wide} pixels wide");
            }
        }

        Assert.Multiple(() => problems.ShouldBeEmpty(), () => site.Pages.Count.ShouldBeGreaterThan(50));
    }

    [Fact]
    public async Task The_survivor_dies_when_the_integration_tests_run()
    {
        IPage page = await site.OpenAsync("");
        ILocator verdict = page.GetByRole(AriaRole.Status).First;
        ILocator code = page.Locator("#demo pre");

        await Expect(verdict).ToContainTextAsync("Survived");
        await Expect(code).ToContainTextAsync("Math.Cosh(");
        await Expect(page.GetByText("The unit tests only try")).ToBeVisibleAsync();

        await page.GetByLabel("Run the integration tests too").CheckAsync();
        await Expect(verdict).ToContainTextAsync("Killed");
        await Expect(verdict).ToContainTextAsync("A_right_triangle");
        await Expect(page.GetByText("The unit tests only try")).Not.ToBeVisibleAsync();

        await page.GetByRole(AriaRole.Button, new() { Name = "Math.Sin → Math.Sinh" }).ClickAsync();
        await Expect(code).ToContainTextAsync("Math.Sinh(");
        await Expect(code).ToContainTextAsync("Math.Cos(");
        await Expect(code).Not.ToContainTextAsync("Math.Cosh(");
    }

    [Theory]
    [InlineData(360)]
    [InlineData(1000)]
    [InlineData(1200)]
    public async Task The_bars_of_the_run_times_have_room(int width)
    {
        IPage page = await site.OpenAsync("");
        await page.SetViewportSizeAsync(width, 800);

        // The longest bar of a group is as wide as its track.
        float[] tracks = await page.EvaluateAsync<float[]>("[...document.querySelectorAll('.bar i')].map(i => i.getBoundingClientRect().width)");

        Assert.Multiple(() => tracks.Length.ShouldBe(13), () => tracks.Min().ShouldBeGreaterThan(45));
    }

    [Fact]
    public async Task Search_finds_a_heading_and_goes_there()
    {
        IPage page = await site.OpenAsync("docs/milestones/index.html");

        await page.Keyboard.PressAsync("/");
        await page.GetByPlaceholder("Search the documentation").FillAsync("time budgets");
        await Expect(page.Locator("#search-results a").First).ToContainTextAsync("Mutant and time budgets");
        await page.Keyboard.PressAsync("Enter");

        await Expect(page).ToHaveURLAsync(BudgetsAddress());
        await Expect(page.Locator("#search")).Not.ToBeVisibleAsync();
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Mutant and time budgets" }).First).ToBeInViewportAsync();
    }

    [Fact]
    public async Task A_command_is_copied()
    {
        IPage page = await site.OpenAsync("");
        await page.Context.GrantPermissionsAsync(["clipboard-read", "clipboard-write"]);

        ILocator button = page.Locator(".hero .copy");
        await button.ClickAsync();

        await Expect(button).ToHaveTextAsync("Copied");
        (await page.EvaluateAsync<string>("navigator.clipboard.readText()")).ShouldBe("dotnet tool install --global dotnet-mutate --prerelease");
    }

    [Fact]
    public async Task The_theme_is_kept_on_the_next_page()
    {
        IPage page = await site.OpenAsync("", new BrowserNewContextOptions { ColorScheme = ColorScheme.Light });
        string light = await BackgroundAsync(page);

        await page.GetByRole(AriaRole.Button, new() { Name = "Dark" }).ClickAsync();
        string dark = await BackgroundAsync(page);
        await page.GetByRole(AriaRole.Link, new() { Name = "Features", Exact = true }).ClickAsync();
        await Expect(page.GetByRole(AriaRole.Button, new() { Name = "Light" })).ToBeVisibleAsync();
        string next = await BackgroundAsync(page);

        Assert.Multiple(() => light.ShouldBe("rgb(255, 255, 255)"), () => dark.ShouldBe("rgb(13, 23, 18)"), () => next.ShouldBe(dark));
    }

    [Fact]
    public async Task Install_shows_one_system_at_a_time()
    {
        IPage page = await site.OpenAsync("#install");
        ILocator panels = page.Locator("[role=tabpanel]:visible");

        await Expect(panels).ToHaveCountAsync(1);
        await page.GetByRole(AriaRole.Tab, new() { Name = "Linux" }).ClickAsync();
        await Expect(panels).ToHaveCountAsync(1);
        await Expect(panels).ToContainTextAsync("install.sh | sh");
        await page.Keyboard.PressAsync("ArrowLeft");
        await Expect(panels).ToContainTextAsync("install.ps1 | iex");
    }

    [Fact]
    public async Task On_a_phone_the_menu_of_the_docs_opens_with_a_button()
    {
        IPage page = await site.OpenAsync("docs/java.html", new BrowserNewContextOptions { ViewportSize = new ViewportSize { Width = 390, Height = 800 } });
        ILocator link = page.Locator("#menu").GetByRole(AriaRole.Link, new() { Name = "PHP" });

        await Expect(link).Not.ToBeVisibleAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Pages" }).ClickAsync();
        await link.ClickAsync();

        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "PHP", Level = 1 })).ToBeVisibleAsync();
    }

    [Fact]
    public async Task An_address_that_is_not_there_leads_back()
    {
        IPage page = await site.OpenAsync("docs/some/old/page.html");

        await Expect(page.GetByRole(AriaRole.Heading, new() { Level = 1 })).ToHaveTextAsync("This page is not there");
        (await page.EvaluateAsync<bool>("document.fonts.ready.then(() => document.fonts.check('16px \"Schibsted Grotesk\"'))")).ShouldBeTrue();
        await page.GetByRole(AriaRole.Link, new() { Name = "quick start" }).ClickAsync();
        await Expect(page.GetByRole(AriaRole.Heading, new() { Level = 1 })).ToHaveTextAsync("Quick start");
    }

    [Fact]
    public async Task Without_scripts_everything_can_be_read_and_no_dead_button_shows()
    {
        IPage page = await site.OpenAsync("", new BrowserNewContextOptions { JavaScriptEnabled = false });

        await Expect(page.Locator("[role=tabpanel]:visible")).ToHaveCountAsync(4);
        await Expect(page.Locator(".tools button:visible, .copy:visible, [role=tab]:visible, .switch:visible")).ToHaveCountAsync(0);
        await Expect(page.Locator("#demo")).ToContainTextAsync("Survived");
    }

    private static Task<string> BackgroundAsync(IPage page) => page.EvaluateAsync<string>("getComputedStyle(document.body).backgroundColor");

    [GeneratedRegex("/mutate\\.net/docs/(budgets|quick-start)\\.html#mutant-and-time-budgets$")]
    private static partial Regex BudgetsAddress();
}
