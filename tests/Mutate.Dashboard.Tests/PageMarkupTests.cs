using AngleSharp.Dom;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using MutateNet.Core;
using MutateNet.Dashboard.Pages;
using MutateNet.Dashboard.Parts;

namespace MutateNet.Dashboard.Tests;

/// <summary>
/// The whole HTML of each page, compared with a file in Expected, one element of the page per line where the page has it so.
/// A page that changes on purpose changes its file: the failing test shows the new HTML.
/// </summary>
public sealed class PageMarkupTests : BunitContext
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 24, 5, 6, 0, TimeSpan.Zero);
    private static readonly DashboardInfo s_info = new("1.0.0", 80, 60, true, true);
    private readonly IDashboardData _data = Substitute.For<IDashboardData>();
    private readonly ILiveFeed _feed = Substitute.For<ILiveFeed>();

    public PageMarkupTests()
    {
        Services.AddSingleton(_data);
        Services.AddSingleton(_feed);
        Services.AddScoped<AdminKey>();
        AddBunitPersistentComponentState();
        Interactive(true);
    }

    private void Interactive(bool interactive) => SetRendererInfo(new RendererInfo(interactive ? "Server" : "Static", interactive));

    private IRenderedComponent<T> At<T>(string address, Action<ComponentParameterCollectionBuilder<T>>? parameters = null)
        where T : IComponent
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo(address);
        return Render<T>(p => parameters?.Invoke(p));
    }

    /// <summary>Compares the page's title and HTML with the file, without the white space around lines.</summary>
    private void Check(IRenderedComponent<IComponent> page, string file, bool titled = true)
    {
        string title = titled ? $"<title>{Render(page.FindComponent<PageTitle>().Instance.ChildContent!).Markup}</title>\n" : "";
        Lines(title + page.Markup).ShouldBe(Lines(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Expected", file + ".html"))), $"the HTML in Expected/{file}.html");
    }

    private static string Lines(string html) => string.Join('\n', html.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0));

    private static LiveRunView Run(string id = "1", LiveState state = LiveState.Running, int done = 1, int? exitCode = null, string? module = null, string project = "app") =>
        new(new LiveRunStart(id, project, "main", module, "1.2.3", s_now), state, "testing", done, 4, new LiveCounts(10, 11, 12, 13, 14, 15, 16, 17, 18, 19, MutationScore.StopsCount), exitCode, s_now);

    private static AddedProject Added(string project = "app") => new(project, true, "https://github.com/acme/app", "", "", "", s_now, "0123456789", 2, null, null, null, null, null);

    [Theory]
    [InlineData("", false, "layout-home")]
    [InlineData("live", true, "layout-live-signed-in")]
    [InlineData("add", false, "layout-add")]
    public void The_layout(string address, bool signedIn, string file) =>
        Check(At<MainLayout>(address, p => p.AddCascadingValue("SignedIn", signedIn).Add(l => l.Body, "<p>the page</p>")), file, titled: false);

    [Fact]
    public void Nothing_found() => Check(At<NotFoundPage>("not-found"), "not-found");

    [Fact]
    public void Home_with_reports_added_projects_and_live_runs()
    {
        _data.HomeAsync().Returns(new HomeData(
            s_info,
            [
                new ProjectSummary("github.com/acme/R&D", 2, 7, s_now, "a/b", "co re", 75),
                new ProjectSummary("app", 3, 8, s_now.AddDays(1), "main", "", 80),
                new ProjectSummary("bad", 4, 9, s_now.AddDays(2), "v1", "m", 59.94),
                new ProjectSummary("none", 1, 1, s_now, "main", "", null),
            ],
            [Added("new") with { Error = "gone" }, Added() with { Activity = "checking" }, Added("bad") with { RunError = "no tests" }, Added("none")],
            [Run(module: "core"), Run("a b", LiveState.Waiting, project: "R&D"), Run("3", LiveState.Ended, exitCode: 0), Run("4", LiveState.Lost)]));

        Check(At<HomePage>(""), "home");
    }

    [Fact]
    public void Home_with_nothing()
    {
        _data.HomeAsync().Returns(new HomeData(s_info, [], [], []));
        Check(At<HomePage>(""), "home-empty");
    }

    [Fact]
    public void Home_with_only_an_added_project()
    {
        _data.HomeAsync().Returns(new HomeData(s_info, [], [Added()], []));
        Check(At<HomePage>(""), "home-added");
    }

    [Fact]
    public void The_live_runs()
    {
        _data.HomeAsync().Returns(new HomeData(s_info, [], [], []), new HomeData(s_info, [], [], [Run(), Run("2", LiveState.Ended, exitCode: 3)]));
        _feed.WatchAsync(null, null!, null!).ReturnsForAnyArgs(Task.FromException<IAsyncDisposable>(new HttpRequestException("no news")));

        Check(At<LiveRunsPage>("live"), "live-empty");
        Check(At<LiveRunsPage>("live"), "live");
    }

    [Fact]
    public void A_live_run()
    {
        var results = new List<LiveResult>
        {
            new(1, "Calc.cs", 7, "arith", "+ to -", "Killed", "CalcTests.Adds"),
            new(2, "R&D.cs", 8, "logic", "a && b", "Survived", null),
            new(3, "Calc.cs", 9, "arith", "* to /", "NoCoverage", null),
        };
        _data.HomeAsync().Returns(new HomeData(s_info, [], [], []));
        _data.LiveRunAsync("1").Returns(
            new LiveRunDetails(Run(), results),
            new LiveRunDetails(Run(), results),
            new LiveRunDetails(Run(state: LiveState.Ended, exitCode: 5, module: "co re", project: "acme/app") with { Counts = LiveCounts.None }, []));

        IRenderedComponent<LiveRunPage> page = At<LiveRunPage>("live/1", p => p.Add(x => x.Id, "1"));
        Check(page, "live-run");
        page.FindAll(".tabs button")[1].Click();
        Check(page, "live-run-survivors");
        page.FindAll(".tabs button")[0].Click();
        Check(page, "live-run");
        Interactive(false);
        IRenderedComponent<LiveRunPage> ended = At<LiveRunPage>("live/1", p => p.Add(x => x.Id, "1"));
        Check(ended, "live-run-ended");
    }

    [Fact]
    public void A_project()
    {
        _data.ProjectAsync("github.com/acme/R&D", "main").Returns(new ProjectData(
            s_info,
            [new VersionSummary("main", "", 90, 10, 3, s_now), new VersionSummary("a/b", "core", 10, 20, 1, s_now.AddDays(1)), new VersionSummary("v1", "", null, 30, 2, s_now)],
            "main",
            [new ScorePoint(s_now, "", 90, 95, 1, 2, 3, 4, 5, 6, 7, "1.0.0", 8, MutationScore.StopsCount)],
            null,
            [Run(project: "github.com/acme/R&D"), Run("2", LiveState.Ended, exitCode: 0)]));

        Check(At<ProjectPage>("projects/github.com%2Facme%2FR%26D?version=main"), "project");
    }

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    [InlineData(false, false, false)]
    public void An_added_project_without_a_report(bool repository, bool canRun, bool interactive)
    {
        Interactive(interactive);
        AddedProject added = Added() with { Repository = repository, Location = repository ? "https://github.com/acme/app" : "/srv/R&D" };
        _data.ProjectAsync("app", null).Returns(new ProjectData(s_info with { CanRun = canRun }, [], null, [], added, []));

        Check(At<ProjectPage>("projects/app"), $"added-{(repository ? "repository" : "folder")}{(canRun ? "-can-run" : "")}");
    }

    [Fact]
    public void An_added_project_with_all_there_is_to_say()
    {
        var added = new AddedProject("app", true, "https://github.com/acme/app", "release/1", "src/App", "--solution", s_now, "0123456789", 1, "no <branch>", s_now.AddDays(1), "no tests", "a <log>\nof two lines", null);
        var project = new ProjectData(s_info, [new VersionSummary("main", "", 90, 10, 3, s_now)], "main", [], added, []);
        _data.ProjectAsync("app", null).Returns(project);
        _data.ActAsync("", "app", ProjectAction.Check).Returns(new ActionResult(401, null, "Wrong <key>."));

        IRenderedComponent<SourcePanel> panel = At<ProjectPage>("projects/app").FindComponent<SourcePanel>();
        panel.FindAll("button").Single(b => b.TextContent == "Remove…").Click();
        panel.Find("form").Submit();
        Check(panel, "added-full", titled: false);

        _data.ProjectAsync("app", null).Returns(project with { Added = added with { RunError = null, RunLog = "", Error = null, Commit = null, Activity = "running tests", Reports = 0 } });
        Check(At<ProjectPage>("projects/app").FindComponent<SourcePanel>(), "added-busy", titled: false);
    }

    [Fact]
    public void Buttons_wait_while_the_dashboard_does_what_was_asked()
    {
        var answer = new TaskCompletionSource<ActionResult>();
        _data.ProjectAsync("app", null).Returns(new ProjectData(s_info, [], null, [], Added(), []));
        _data.ActAsync("", "app", ProjectAction.Check).Returns(new ActionResult(401, null, "Wrong key."));
        _data.ActAsync("", "app", ProjectAction.Run).Returns(answer.Task);
        IRenderedComponent<ProjectPage> page = At<ProjectPage>("projects/app");
        page.Find("form").Submit();
        page.Find("[role=alert]").TextContent.ShouldBe("Wrong key.");

        page.FindAll("button").Single(b => b.TextContent == "Run mutation tests").Click();

        Assert.Multiple(
            () => page.Find("fieldset").HasAttribute("disabled").ShouldBeTrue(),
            () => page.FindAll("[role=alert]").ShouldBeEmpty());
        answer.SetResult(new ActionResult(200, "app", null));
        page.WaitForAssertion(() => page.Find("fieldset").HasAttribute("disabled").ShouldBeFalse());
    }

    [Theory]
    [InlineData(null, "report")]
    [InlineData("a/b", "report-module")]
    public void A_report(string? module, string file)
    {
        _data.ReportAsync("R&D", "v/1", module).Returns(new ReportData(s_now, 75, ["", "core", "a/b"]));
        Check(At<ReportPage>("reports/R%26D/v%2F1" + (module is null ? "" : "?module=" + Uri.EscapeDataString(module))), file);
    }

    [Fact]
    public void A_report_without_modules()
    {
        _data.ReportAsync("app", "main", null).Returns(new ReportData(s_now, 75, [""]));
        Check(At<ReportPage>("reports/app/main"), "report-plain");
    }

    [Fact]
    public void The_form_that_adds_a_project()
    {
        var answer = new TaskCompletionSource<ActionResult>();
        _data.AddAsync(null!, null!).ReturnsForAnyArgs(new ActionResult(400, null, "No <such> thing."), new ActionResult(400, null, "Still no."));
        IRenderedComponent<AddPage> page = At<AddPage>("add");
        Check(page, "add");

        page.Find("#address").Change("https://github.com/acme/app");
        page.Find("#branch").Change("release/1");
        page.Find("#name").Change("shop");
        page.Find("#directory").Change("src/Shop");
        page.Find("#arguments").Change("--solution Shop.slnx");
        page.Find("#key").Change("secret");
        page.Find("form").Submit();
        Check(page, "add-refused");
        page.FindAll("input[type=radio]")[1].Change("on");
        page.Find("#folder").Change("/srv/shop");
        page.Find("form").Submit();
        Check(page, "add-folder");

        _data.AddAsync(null!, null!).ReturnsForAnyArgs(answer.Task);
        page.Find("form").Submit();
        Assert.Multiple(
            () => page.Find("fieldset").HasAttribute("disabled").ShouldBeTrue(),
            () => page.FindAll("[role=alert]").ShouldBeEmpty());
        answer.SetResult(new ActionResult(400, null, "No."));
        page.WaitForAssertion(() => page.Find("fieldset").HasAttribute("disabled").ShouldBeFalse());
        Received.InOrder(() =>
        {
            _data.AddAsync("secret", new NewProject("shop", null, "https://github.com/acme/app", "release/1", "src/Shop", "--solution Shop.slnx"));
            _data.AddAsync("secret", new NewProject("shop", "/srv/shop", null, null, "src/Shop", "--solution Shop.slnx"));
            _data.AddAsync("secret", new NewProject("shop", "/srv/shop", null, null, "src/Shop", "--solution Shop.slnx"));
        });
    }

    [Fact]
    public async Task A_folder_typed_before_the_choice_of_a_repository_is_not_sent()
    {
        _data.AddAsync(null!, null!).ReturnsForAnyArgs(new ActionResult(400, null, "No."));
        IRenderedComponent<AddPage> page = At<AddPage>("add");
        page.FindAll("input[type=radio]")[1].Change("on");
        page.Find("#folder").Change("/srv/shop");
        page.FindAll("input[type=radio]")[0].Change("on");
        page.Find("#address").Change("https://github.com/acme/app");
        page.Find("form").Submit();

        await _data.Received(1).AddAsync("", new NewProject(null, null, "https://github.com/acme/app", null, null, null));
    }

    [Theory]
    [InlineData(3, 4, "75")]
    [InlineData(2, 3, "66")]
    [InlineData(5, 5, "100")]
    public void How_far_a_run_is(int done, int toTest, string percent)
    {
        IRenderedComponent<LiveProgress> progress = Render<LiveProgress>(p => p.Add(x => x.View, Run(done: done) with { ToTest = toTest }).Add(x => x.Dashboard, s_info));

        progress.Find("[role=progressbar]").GetAttribute("aria-valuenow").ShouldBe(percent);
    }

    [Fact]
    public void A_score_with_a_fraction_is_drawn_to_a_tenth()
    {
        ScorePoint[] history = [new(s_now, "", 66.66, 66.66, 1, 2, 3, 4, 5, 6, 7, "1.0.0", 8, MutationScore.StopsCount)];

        IRenderedComponent<ScoreChart> chart = Render<ScoreChart>(p => p.Add(x => x.History, history).Add(x => x.Dashboard, s_info));

        chart.Find("circle").GetAttribute("cy").ShouldBe("78.7");
    }

    [Fact]
    public void Whether_somebody_signed_in_does_not_change_while_a_page_is_open()
    {
        _data.HomeAsync().Returns(new HomeData(s_info, [], [], []));

        IRenderedComponent<Routes> routes = At<Routes>("", p => p.Add(r => r.SignedIn, true));

        CascadingValue<bool> signedIn = routes.FindComponent<CascadingValue<bool>>().Instance;
        (signedIn.Name, signedIn.Value, signedIn.IsFixed).ShouldBe(("SignedIn", true, true));
    }

    [Fact]
    public void The_form_waits_for_the_browser_to_take_over()
    {
        Interactive(false);
        At<AddPage>("add").Find("fieldset").HasAttribute("disabled").ShouldBeTrue();
    }

    [Fact]
    public void The_chart()
    {
        static ScorePoint Point(double hours, string module, double? score) => new(s_now.AddHours(hours), module, score, score, 1, 2, 3, 4, 5, 6, 7, "1.0.0", 8, hours < 2 ? MutationScore.StopsLeftOut : MutationScore.StopsCount);
        ScorePoint[] many = [Point(3, "", 90), Point(1, "core", 50.25), Point(2, "", 100), Point(0, "core", 0), .. Enumerable.Range(0, 5).Select(i => Point(4, $"m{i}", 60)), Point(9, "", null)];

        Assert.Multiple(
            () => Check(Render<ScoreChart>(p => p.Add(c => c.History, many).Add(c => c.Dashboard, s_info with { High = 82.5 })), "chart", titled: false),
            () => Check(Render<ScoreChart>(p => p.Add(c => c.History, [Point(0, "core", 55)]).Add(c => c.Dashboard, s_info)), "chart-one", titled: false),
            () => Check(Render<ScoreChart>(p => p.Add(c => c.History, [Point(0, "", null)]).Add(c => c.Dashboard, s_info)), "chart-none", titled: false));
    }
}
