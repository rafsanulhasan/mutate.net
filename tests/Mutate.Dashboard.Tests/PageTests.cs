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
        Services.AddSingleton<Microsoft.AspNetCore.Http.IHttpContextAccessor>(new Microsoft.AspNetCore.Http.HttpContextAccessor());
        AddBunitPersistentComponentState();
        SetRendererInfo(new RendererInfo("Server", isInteractive: true));
    }

    private static LiveRunView Run(LiveState state = LiveState.Running, int done = 1, int? exitCode = null, string project = "app") =>
        new(new LiveRunStart("1", project, "main", null, "1.0.0", s_now), state, "testing", done, 4, LiveCounts.None with { Killed = 1, Pending = 3 }, exitCode, s_now);

    private static AddedProject Added(string? activity = null, string? error = null) =>
        new("app", true, "https://github.com/acme/app", "", "", "", s_now, "0123456789", 0, error, null, null, null, activity);

    private static ScorePoint Point(double hours, string module, double? score) =>
        new(s_now.AddHours(hours), module, score, score, Killed: 1, Survived: 2, Timeout: 3, HitLimit: 4, CompileError: 5, NoCoverage: 6, Total: 9, "1.0.0", Unconfirmed: 0, MutationScore.StopsCount);

    private IRenderedComponent<T> At<T>(string address, Action<ComponentParameterCollectionBuilder<T>>? parameters = null)
        where T : IComponent
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo(address);
        return Render<T>(p => parameters?.Invoke(p));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_layout_offers_to_sign_out_only_after_a_sign_in(bool signedIn)
    {
        IRenderedComponent<MainLayout> layout = Render<MainLayout>(p => p.AddCascadingValue("SignedIn", signedIn));

        IElement? form = layout.FindAll("header form").SingleOrDefault();
        Assert.Equal(signedIn ? "sign-out" : null, form?.GetAttribute("action"));
        Assert.Equal(signedIn ? "post" : null, form?.GetAttribute("method"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_sign_in_page_says_when_a_key_was_wrong(bool wrong)
    {
        IRenderedComponent<Components.SignInPage> page = Render<Components.SignInPage>(p => p.Add(c => c.Return, "/live").Add(c => c.Wrong, wrong));

        Assert.Equal("/live", page.Find("input[name=return]").GetAttribute("value"));
        Assert.Equal(wrong ? "problem" : null, page.Find("input[name=key]").GetAttribute("aria-describedby"));
        Assert.Equal(wrong ? 1 : 0, page.FindAll("#problem[role=alert]").Count);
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

    [Fact]
    public void News_that_comes_while_a_page_reads_its_data_is_not_lost()
    {
        static LiveResult Result(int id) => new(id, "Calc.cs", id, "arith", "+ to -", "Killed", null);
        var before = new LiveRunDetails(Run(), [Result(1)]);
        _data.Live = before;
        _data.LiveLater = new TaskCompletionSource<LiveRunDetails?>();
        IRenderedComponent<LiveRunPage> page = At<LiveRunPage>("live/1", p => p.Add(x => x.Id, "1"));

        _data.Tell(new LiveRunNews(Run(done: 2) with { ChangedAt = s_now.AddSeconds(1) }, [Result(2)]));
        _data.LiveLater.SetResult(before);
        page.WaitForAssertion(() => Assert.Equal(2, page.FindAll("tbody tr").Count));
        Assert.Contains("2 of 4 mutants tested", page.Markup, StringComparison.Ordinal);

        // News from before the data says nothing new.
        _data.Tell(new LiveRunNews(Run(done: 1), []));
        Assert.Contains("2 of 4 mutants tested", page.Markup, StringComparison.Ordinal);
        Assert.Equal(2, LiveList.With([Run(done: 2) with { ChangedAt = s_now.AddSeconds(1) }], Run(done: 1)).Single().Done);
    }

    [Fact]
    public void The_list_of_live_runs_follows_the_news()
    {
        IRenderedComponent<LiveRunsPage> page = At<LiveRunsPage>("live");
        page.Find(".empty").TextContent.ShouldStartWith("Nothing runs right now.", Case.Sensitive);

        _data.Tell(new LiveRunNews(Run(), []));

        page.WaitForAssertion(() => page.Find("a.live").GetAttribute("href").ShouldBe("live/1"));
        page.FindAll(".empty").ShouldBeEmpty();
    }

    [Fact]
    public void A_report_page_links_its_modules()
    {
        _data.Report = new ReportData(s_now, 75, ["", "core", "a/b"]);

        IRenderedComponent<ReportPage> page = At<ReportPage>("reports/app/main?module=core");
        // A report does not change with the news of a run.
        _data.Tell(new LiveRunNews(Run(), []));

        Assert.Multiple(
            () => page.FindAll("nav a").Skip(1).Take(4).Select(a => a.TextContent).ShouldBe(["app", "all", "core", "a/b"]),
            () => page.Find("nav a.on").TextContent.ShouldBe("core"));
    }

    [Fact]
    public void A_project_page_takes_the_news_of_its_own_runs_only()
    {
        _data.Project = new ProjectData(s_info, [], null, [], Added(), []);
        IRenderedComponent<ProjectPage> page = At<ProjectPage>("projects/app");

        _data.Tell(new LiveRunNews(Run(project: "other"), []));
        page.FindAll("a.live").ShouldBeEmpty();
        _data.Tell(new LiveRunNews(Run(), []));
        page.WaitForAssertion(() => page.FindAll("a.live").ShouldHaveSingleItem());

        // The run has ended: its report is there now.
        _data.Project = new ProjectData(s_info, [new VersionSummary("main", "", 90, 10, 3, s_now)], "main", [], Added(), []);
        _data.Tell(new LiveRunNews(Run(LiveState.Ended, exitCode: 0), []));
        page.WaitForAssertion(() => page.Markup.ShouldContain("reports/app/main", Case.Sensitive));
        page.FindAll("a.live").ShouldBeEmpty();
    }

    [Fact]
    public void While_a_project_is_busy_the_pages_ask_again()
    {
        _data.Home = new HomeData(s_info, [], [Added("checking")], []);
        IRenderedComponent<HomePage> page = At<HomePage>("");
        page.Find(".tag.busy").TextContent.ShouldBe("checking");

        // The dashboard is away for a moment, and then done.
        _data.HomeFails = 1;
        _data.Home = new HomeData(s_info, [], [Added()], []);
        page.WaitForAssertion(() => page.FindAll(".tag.busy").ShouldBeEmpty(), TimeSpan.FromSeconds(20));
        _data.HomeFails.ShouldBe(0);
    }

    [Fact]
    public void A_busy_project_page_asks_again_too()
    {
        _data.Project = new ProjectData(s_info, [], null, [], Added("checking"), []);
        IRenderedComponent<ProjectPage> page = At<ProjectPage>("projects/app");

        _data.Project = new ProjectData(s_info, [], null, [], Added(), []);

        page.WaitForAssertion(() => page.FindAll(".tag.busy").ShouldBeEmpty(), TimeSpan.FromSeconds(20));
    }

    [Fact]
    public void Another_run_in_the_same_page_ends_the_news_of_the_first()
    {
        _data.Live = new LiveRunDetails(Run(), []);
        IRenderedComponent<LiveRunPage> page = At<LiveRunPage>("live/1", p => p.Add(x => x.Id, "1"));
        (_data.Watched, _data.Unwatched).ShouldBe(("1", 0));

        Services.GetRequiredService<NavigationManager>().NavigateTo("live/2");
        page.Render(p => p.Add(x => x.Id, "2"));

        page.WaitForAssertion(() => (_data.Watched, _data.Unwatched).ShouldBe(("2", 1)));
    }

    [Fact]
    public void A_page_without_news_shows_what_there_was()
    {
        _data.Watching = Task.FromException(new HttpRequestException("gone"));
        _data.Home = new HomeData(s_info, [], [], [Run()]);

        At<HomePage>("").FindAll("a.live").ShouldHaveSingleItem();
    }

    [Fact]
    public async Task A_page_that_closes_before_the_news_begins_ends_them()
    {
        var watching = new TaskCompletionSource();
        _data.Watching = watching.Task;
        At<HomePage>("");

        await DisposeComponentsAsync();
        _data.Unwatched.ShouldBe(0);
        watching.SetResult();

        await _data.FirstUnwatched.Task.WaitAsync(TimeSpan.FromSeconds(20), Xunit.TestContext.Current.CancellationToken);
    }

    [Fact]
    public void Every_verdict_has_words_and_the_tabs_go_back_and_forth()
    {
        string[] verdicts = ["Killed", "Survived", "Timeout", "NoCoverage", "CompileError", "RuntimeError"];
        _data.Live = new LiveRunDetails(Run(), [.. verdicts.Select((v, i) => new LiveResult(i, "Calc.cs", i, "arith", "+ to -", v, null))]);
        IRenderedComponent<LiveRunPage> page = At<LiveRunPage>("live/1", p => p.Add(x => x.Id, "1"));
        string[] Shown() => [.. page.FindAll(".verdict").Select(v => v.TextContent)];

        Shown().ShouldBe(["Runtime error", "Compile error", "No coverage", "Timeout", "Survived", "Killed"]);
        page.FindAll(".tabs button")[1].Click();
        Shown().ShouldBe(["Survived"]);
        page.FindAll(".tabs button")[0].Click();
        Shown().Length.ShouldBe(6);
    }

    [Fact]
    public void An_added_project_shows_its_last_run_and_what_the_dashboard_says_no_to()
    {
        _data.Project = new ProjectData(s_info, [], null, [], Added() with { RunAt = s_now, RunError = "no tests", RunLog = "a log", Repository = false }, []);
        IRenderedComponent<ProjectPage> page = At<ProjectPage>("projects/app");
        Assert.Multiple(
            () => page.Markup.ShouldContain("without a report", Case.Sensitive),
            () => (page.Find(".problem").TextContent, page.Find("details pre").TextContent).ShouldBe(("no tests", "a log")));
        IElement Button(string text) => page.FindAll("button").Single(b => b.TextContent.StartsWith(text, StringComparison.Ordinal));

        Button("Remove…").Click();
        Button("Cancel").Click();
        Button("Remove…").Click();
        _data.Answer = new ActionResult(401, null, "Wrong key.");
        Button("Remove, keep").Click();

        Assert.Multiple(
            () => page.Find("[role=alert]").TextContent.ShouldBe("Wrong key."),
            () => _data.Acted.ShouldHaveSingleItem().Action.ShouldBe(ProjectAction.Remove),
            () => Services.GetRequiredService<NavigationManager>().Uri.ShouldEndWith("/projects/app", Case.Sensitive));
        _data.Project = _data.Project with { Added = Added() with { RunAt = s_now } };
        At<ProjectPage>("projects/app").Markup.ShouldContain("with a report", Case.Sensitive);
    }

    [Fact]
    public void The_form_goes_back_from_a_folder_to_a_repository()
    {
        IRenderedComponent<AddPage> page = At<AddPage>("add");

        page.FindAll("input[type=radio]")[1].Change("on");
        page.FindAll("#address").ShouldBeEmpty();
        page.FindAll("input[type=radio]")[0].Change("on");

        Assert.Multiple(
            () => page.FindAll("#address").ShouldHaveSingleItem(),
            () => page.FindAll("#folder").ShouldBeEmpty());
    }

    [Fact]
    public void An_added_project_shows_its_branch_and_folder_and_that_it_was_not_checked_yet()
    {
        _data.Project = new ProjectData(s_info, [], null, [], Added() with { Branch = "release/1", Directory = "src/App", Reports = 1, Commit = null }, []);
        string text = At<ProjectPage>("projects/app").Find("dl").TextContent;
        Assert.Multiple(
            () => text.ShouldContain("https://github.com/acme/app · release/1 · src/App", Case.Sensitive),
            () => text.ShouldContain("2026-12-24 05:06 UTC, 1 report there", Case.Sensitive));

        _data.Project = _data.Project with { Added = Added() with { CheckedAt = null, Commit = "0123" } };
        At<ProjectPage>("projects/app").Find("dl").TextContent.ShouldContain("not yet", Case.Sensitive);
        _data.Project = _data.Project with { Added = Added() with { Commit = "0123" } };
        At<ProjectPage>("projects/app").Find("dl").TextContent.ShouldContain("UTC at 0123, 0 reports there", Case.Sensitive);
    }

    [Fact]
    public void A_run_of_one_module_names_it_and_a_run_that_just_began_has_no_results()
    {
        LiveRunView view = Run() with { Phase = "", ToTest = 0, Done = 0, Counts = LiveCounts.None };
        view = view with { Run = view.Run with { Module = "core" } };
        _data.Home = new HomeData(s_info, [], [], [view]);
        _data.Live = new LiveRunDetails(view, []);

        At<HomePage>("").Find("a.live .title").TextContent.ShouldBe("app main (core)");
        IRenderedComponent<LiveRunPage> page = At<LiveRunPage>("live/1", p => p.Add(x => x.Id, "1"));
        Assert.Multiple(
            () => page.Find("h1").TextContent.ShouldBe("app main (core)"),
            () => page.Find(".live-line .muted").TextContent.Trim().ShouldBe("Running"),
            () => page.Find("[role=progressbar]").GetAttribute("aria-valuenow").ShouldBe("0"),
            () => page.Find(".empty").TextContent.ShouldBe("No mutant tested yet."));
        page.FindAll(".tabs button")[1].Click();
        page.Find(".empty").TextContent.ShouldBe("None so far.");
    }

    [Fact]
    public async Task A_page_where_nothing_goes_on_does_not_ask_again()
    {
        IRenderedComponent<LiveRunsPage> page = At<LiveRunsPage>("live");
        _data.Home = new HomeData(s_info, [], [], [Run()]);

        await Task.Delay(TimeSpan.FromSeconds(2.5), Xunit.TestContext.Current.CancellationToken);

        page.FindAll("a.live").ShouldBeEmpty();
    }

    [Theory]
    [InlineData("reports/app/main?module=a", "reports/", "app/main")]
    [InlineData("Reports/app#top", "reports/", "app")]
    [InlineData("projects/app", "reports/", "")]
    public void The_rest_of_an_address_is_what_comes_after_the_page(string address, string page, string rest) => Links.Rest(address, page).ShouldBe(rest);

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

        /// <summary>The answer once the page gets news, for a test that delays it.</summary>
        public TaskCompletionSource<LiveRunDetails?>? LiveLater { get; set; }

        public ActionResult Answer { get; set; } = new(200, "app", null);

        public (string, string?) AskedProject { get; private set; }

        public List<(string Key, ProjectAction Action)> Acted { get; } = [];

        public List<NewProject> AddedProjects { get; } = [];

        public string? Watched { get; private set; }

        public void Tell(LiveRunNews news) => _onNews!(news);

        public ReportData? Report { get; set; }

        /// <summary>How many of the next calls fail.</summary>
        public int HomeFails { get; set; }

        /// <summary>What beginning to watch waits for.</summary>
        public Task Watching { get; set; } = Task.CompletedTask;

        /// <summary>How many times watching ended.</summary>
        public int Unwatched { get; private set; }

        public TaskCompletionSource FirstUnwatched { get; } = new();

        public Task<HomeData> HomeAsync()
        {
            if (HomeFails > 0)
            {
                HomeFails--;
                return Task.FromException<HomeData>(new HttpRequestException("away"));
            }

            return Task.FromResult(Home);
        }

        public Task<ProjectData> ProjectAsync(string project, string? version)
        {
            AskedProject = (project, version);
            return Task.FromResult(Project);
        }

        public Task<ReportData?> ReportAsync(string project, string version, string? module) => Task.FromResult(Report);

        public Task<IReadOnlyList<LiveRunView>> LiveRunsAsync() => Task.FromResult(Home.Live);

        public Task<LiveRunDetails?> LiveRunAsync(string id) => _onNews is null ? Task.FromResult(Live) : LiveLater?.Task ?? Task.FromResult(Live);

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

        public async Task<IAsyncDisposable> WatchAsync(string? id, Func<LiveRunNews, Task> onNews, Func<Task> onGap)
        {
            Watched = id;
            _onNews = onNews;
            await Watching;
            return new Watch(this);
        }

        private sealed class Watch(FakeData data) : IAsyncDisposable
        {
            public ValueTask DisposeAsync()
            {
                data.Unwatched++;
                data.FirstUnwatched.TrySetResult();
                return ValueTask.CompletedTask;
            }
        }
    }
}
