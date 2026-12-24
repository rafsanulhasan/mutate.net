using AngleSharp.Dom;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using MutateNet.Core;
using MutateNet.Dashboard.Pages;
using MutateNet.Dashboard.Parts;

namespace MutateNet.Dashboard.Tests;

/// <summary>The Blazor pages, with data and news made up here.</summary>
public sealed class PageTests : BunitContext
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 24, 5, 6, 0, TimeSpan.Zero);
    private static readonly DashboardInfo s_info = new("1.0.0", 80, 60, true, true);
    private readonly FakeData _data = new();

    public PageTests()
    {
        Services.AddSingleton<IDashboardData>(_data);
        Services.AddSingleton<ILiveFeed>(_data);
        Services.AddScoped<AdminKey>();
        AddBunitPersistentComponentState();
        SetRendererInfo(new RendererInfo("Server", isInteractive: true));
    }

    private static LiveRunView Run(LiveState state = LiveState.Running, int done = 1, int? exitCode = null, string project = "app") =>
        new(new LiveRunStart("1", project, "main", null, "1.0.0", s_now), state, "testing", done, 4, LiveCounts.None with { Killed = 1, Pending = 3 }, exitCode, s_now);

    private static AddedProject Added(string? activity = null, string? error = null) =>
        new("app", true, "https://github.com/acme/app", "", "", "", s_now, "0123456789", 0, error, null, null, null, activity);

    private static ScorePoint Point(double hours, string module, double? score) =>
        new(s_now.AddHours(hours), module, score, score, Killed: 1, Survived: 2, Timeout: 3, HitLimit: 4, CompileError: 5, NoCoverage: 6, Total: 9, "1.0.0");

    private IRenderedComponent<T> At<T>(string address, Action<ComponentParameterCollectionBuilder<T>>? parameters = null)
        where T : IComponent
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo(address);
        return Render<T>(p => parameters?.Invoke(p));
    }

    [Fact]
    public void Home_lists_reports_added_projects_and_live_runs()
    {
        _data.Home = new HomeData(s_info,
            [new ProjectSummary("github.com/acme/R&D", 2, 7, s_now, "a/b", "co re", 75)],
            [Added(error: "gone")], [Run()]);

        IRenderedComponent<HomePage> page = At<HomePage>("");

        Assert.Equal(["projects/github.com%2Facme%2FR%26D", "reports/github.com%2Facme%2FR%26D/a%2Fb?module=co%20re", "projects/app"], page.FindAll("table a").Select(a => a.GetAttribute("href")));
        Assert.Contains("needs attention", page.Markup, StringComparison.Ordinal);
        Assert.Equal("live/1", page.Find("a.live").GetAttribute("href"));
        Assert.Contains("1 of 4 mutants tested", page.Markup, StringComparison.Ordinal);

        _data.Tell(new LiveRunNews(Run(done: 2), []));
        page.WaitForAssertion(() => Assert.Contains("2 of 4 mutants tested", page.Markup, StringComparison.Ordinal));
        _data.Home = _data.Home with { Live = [] };
        _data.Tell(new LiveRunNews(Run(LiveState.Ended, exitCode: 0), []));
        page.WaitForAssertion(() => Assert.Empty(page.FindAll("a.live")));
    }

    [Fact]
    public void An_empty_home_says_how_to_begin() => Assert.Equal("add", At<HomePage>("").Find(".empty a").GetAttribute("href"));

    [Fact]
    public void A_project_shows_versions_history_and_a_badge()
    {
        _data.Project = new ProjectData(s_info, [new VersionSummary("main", "", 90, 10, 3, s_now), new VersionSummary("a/b", "core", 10, 20, 1, s_now)], "main", [Point(0, "", 90), Point(1, "core", 50), Point(2, "", null)], null, []);

        IRenderedComponent<ProjectPage> page = At<ProjectPage>("projects/github.com%2Facme%2Fapp?version=main");

        Assert.Equal(("github.com/acme/app", "main"), _data.AskedProject);
        Assert.Equal("projects/github.com%2Facme%2Fapp?version=a%2Fb", page.FindAll("table a")[^1].GetAttribute("href"));
        Assert.Equal(2, page.FindAll("polyline").Count);
        Assert.Equal("[![Mutation score](http://localhost/api/badges/github.com/acme/app/main)](http://localhost/reports/github.com%2Facme%2Fapp/main)", page.Find("pre").TextContent);
        Assert.Empty(page.FindAll(".panel"));
    }

    [Fact]
    public void An_added_project_can_be_checked_run_and_removed()
    {
        _data.Project = new ProjectData(s_info, [], null, [], Added(error: "no such repository"), []);
        IRenderedComponent<ProjectPage> page = At<ProjectPage>("projects/app");
        Assert.Contains("at 01234567, 0 reports there", page.Markup, StringComparison.Ordinal);
        Assert.Equal("no such repository", page.Find(".problem").TextContent);
        IElement Button(string text) => page.FindAll("button").Single(b => b.TextContent.StartsWith(text, StringComparison.Ordinal));

        page.Find("input[type=password]").Input("secret");
        page.Find("form").Submit();
        Button("Run mutation tests").Click();
        Button("Remove").Click();
        Button("Remove with its reports").Click();

        Assert.Equal([("secret", ProjectAction.Check), ("secret", ProjectAction.Run), ("secret", ProjectAction.RemoveWithReports)], _data.Acted);
        Assert.Equal("http://localhost/", Services.GetRequiredService<NavigationManager>().Uri);
    }

    [Fact]
    public void Without_runs_there_is_no_button_for_them_and_a_busy_project_has_none()
    {
        _data.Project = new ProjectData(s_info with { CanRun = false }, [], null, [], Added(), []);
        Assert.DoesNotContain("Run mutation tests", At<ProjectPage>("projects/app").Markup, StringComparison.Ordinal);
        _data.Project = new ProjectData(s_info, [], null, [], Added("checking"), []);
        IRenderedComponent<ProjectPage> busy = At<ProjectPage>("projects/app");
        Assert.Empty(busy.FindAll("button"));
        Assert.Contains("checking", busy.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void A_project_is_added_by_address_or_folder()
    {
        IRenderedComponent<AddPage> page = At<AddPage>("add");
        page.Find("input[placeholder^=https]").Change("https://github.com/acme/app");
        page.Find("input[type=password]").Change("secret");
        _data.Answer = new ActionResult(400, null, "No.");
        page.Find("form").Submit();
        Assert.Equal("No.", page.Find(".problem").TextContent);

        page.FindAll("input[type=radio]")[1].Change("on");
        page.Find("input[placeholder^='/home']").Change("/srv/app");
        _data.Answer = new ActionResult(201, "a/b", null);
        page.Find("form").Submit();

        Assert.Equal([new NewProject(null, null, "https://github.com/acme/app", null, null, null), new NewProject(null, "/srv/app", null, null, null, null)], _data.AddedProjects);
        Assert.Equal("http://localhost/projects/a%2Fb", Services.GetRequiredService<NavigationManager>().Uri);
    }

    [Fact]
    public void A_live_run_shows_results_as_they_come_and_a_link_at_the_end()
    {
        static LiveResult Result(int id, string status) => new(id, "Calc.cs", id, "arith", "+ to -", status, null);
        _data.Live = new LiveRunDetails(Run(), [Result(1, "Killed")]);
        IRenderedComponent<LiveRunPage> page = At<LiveRunPage>("live/1", p => p.Add(x => x.Id, "1"));
        Assert.Equal("1", _data.Watched);

        _data.Tell(new LiveRunNews(Run(done: 3), [Result(2, "Survived"), Result(3, "HitLimit"), Result(1, "Survived")]));
        page.WaitForAssertion(() => Assert.Equal(["Survived Calc.cs:1", "Hit limit Calc.cs:3", "Survived Calc.cs:2"], page.FindAll("tbody tr").Select(r => $"{r.Children[0].TextContent} {r.Children[1].TextContent}")));
        page.FindAll(".tabs button")[1].Click();
        Assert.Equal(2, page.FindAll("tbody tr").Count);

        _data.Tell(new LiveRunNews(Run(LiveState.Ended, 4, 3), []));
        page.WaitForAssertion(() => Assert.Equal("reports/app/main", page.FindAll("a").Single(a => a.TextContent == "Open the report").GetAttribute("href")));
        Assert.Contains("Finished below the break threshold", page.Markup, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(LiveState.Waiting, null, "Lost the connection, waiting for it to come back")]
    [InlineData(LiveState.Lost, null, "Stopped without a word")]
    [InlineData(LiveState.Ended, 0, "Finished")]
    [InlineData(LiveState.Ended, 1, "Failed")]
    [InlineData(LiveState.Ended, 4, "Ended before every mutant was tested")]
    [InlineData(LiveState.Ended, 5, "Finished with survivors")]
    [InlineData(LiveState.Running, null, "Testing")]
    public void A_run_says_where_it_stands(LiveState state, int? exitCode, string text) => Assert.Equal(text, LiveProgress.Text(Run(state, exitCode: exitCode)));

    private sealed class FakeData : IDashboardData, ILiveFeed
    {
        private Func<LiveRunNews, Task>? _onNews;

        public HomeData Home { get; set; } = new(s_info, [], [], []);

        public ProjectData Project { get; set; } = new(s_info, [], null, [], null, []);

        public LiveRunDetails? Live { get; set; }

        public ActionResult Answer { get; set; } = new(200, "app", null);

        public (string, string?) AskedProject { get; private set; }

        public List<(string Key, ProjectAction Action)> Acted { get; } = [];

        public List<NewProject> AddedProjects { get; } = [];

        public string? Watched { get; private set; }

        public void Tell(LiveRunNews news) => _onNews!(news);

        public Task<HomeData> HomeAsync() => Task.FromResult(Home);

        public Task<ProjectData> ProjectAsync(string project, string? version)
        {
            AskedProject = (project, version);
            return Task.FromResult(Project);
        }

        public Task<ReportData?> ReportAsync(string project, string version, string? module) => Task.FromResult<ReportData?>(null);

        public Task<IReadOnlyList<LiveRunView>> LiveRunsAsync() => Task.FromResult(Home.Live);

        public Task<LiveRunDetails?> LiveRunAsync(string id) => Task.FromResult(Live);

        public Task<ActionResult> AddAsync(string key, NewProject project)
        {
            Assert.Equal("secret", key);
            AddedProjects.Add(project);
            return Task.FromResult(Answer);
        }

        public Task<ActionResult> ActAsync(string key, string project, ProjectAction action)
        {
            Acted.Add((key, action));
            return Task.FromResult(Answer);
        }

        public Task<IAsyncDisposable> WatchAsync(string? id, Func<LiveRunNews, Task> onNews, Func<Task> onGap)
        {
            Watched = id;
            _onNews = onNews;
            return Task.FromResult<IAsyncDisposable>(new Nothing());
        }

        private sealed class Nothing : IAsyncDisposable
        {
            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }
}
