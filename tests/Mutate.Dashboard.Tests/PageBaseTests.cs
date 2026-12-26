using System.Runtime.CompilerServices;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using MutateNet.Core;
using MutateNet.Dashboard.Pages;

namespace MutateNet.Dashboard.Tests;

/// <summary>When the pages read their data, watch the news and stop, counted call by call.</summary>
public sealed class PageBaseTests : BunitContext
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 24, 5, 6, 0, TimeSpan.Zero);
    private static readonly DashboardInfo s_info = new("1.0.0", 80, 60, true, true);
    private static readonly HomeData s_empty = new(s_info, [], [], []);
    private readonly IDashboardData _data = Substitute.For<IDashboardData>();
    private readonly ILiveFeed _feed = Substitute.For<ILiveFeed>();
    private readonly IAsyncDisposable _watch = Substitute.For<IAsyncDisposable>();

    public PageBaseTests()
    {
        Services.AddSingleton(_data);
        Services.AddSingleton(_feed);
        Services.AddScoped<AdminKey>();
        AddBunitPersistentComponentState();
        SetRendererInfo(new RendererInfo("Server", isInteractive: true));
        _feed.WatchAsync(null, null!, null!).ReturnsForAnyArgs(_watch);
        _data.HomeAsync().Returns(s_empty);
    }

    private static LiveRunView Run(LiveState state = LiveState.Running, string project = "app") =>
        new(new LiveRunStart("1", project, "main", null, "1.0.0", s_now), state, "testing", 1, 4, LiveCounts.None, state == LiveState.Ended ? 0 : null, s_now);

    private NavigationManager Navigation => Services.GetRequiredService<NavigationManager>();

    private Task Tell(LiveRunNews news) => LastWatch<Func<LiveRunNews, Task>>(1)(news);

    /// <summary>An argument of the newest call that began to watch.</summary>
    private T LastWatch<T>(int argument) => (T)_feed.ReceivedCalls().Last().GetArguments()[argument]!;

    [Fact]
    public void A_page_reads_once_at_first_and_once_more_when_the_news_begins_and_not_for_the_same_address()
    {
        IRenderedComponent<Probe> page = Render<Probe>();
        (page.Instance.Loads, page.Instance.LoadedFor).ShouldBe((2, ""));

        page.Render();
        Navigation.NavigateTo("#top");
        page.Render();
        Assert.Multiple(
            () => page.Instance.Loads.ShouldBe(2),
            () => _feed.ReceivedCalls().Count().ShouldBe(1));

        Navigation.NavigateTo("other?a=1");
        page.Render();
        (page.Instance.Loads, page.Instance.LoadedFor).ShouldBe((3, "other?a=1"));
    }

    [Fact]
    public async Task A_page_about_another_run_watches_that_one_and_ends_each_watch_once()
    {
        IRenderedComponent<Probe> page = Render<Probe>(p => p.Add(x => x.Run, "1"));
        _feed.ReceivedCalls().Select(c => c.GetArguments()[0]).ShouldBe(["1"]);

        _feed.WatchAsync("2", Arg.Any<Func<LiveRunNews, Task>>(), Arg.Any<Func<Task>>()).Returns(Task.FromException<IAsyncDisposable>(new HttpRequestException("gone")));
        page.Render(p => p.Add(x => x.Run, "2"));
        await _watch.Received(1).DisposeAsync();
        await page.Instance.DisposeAsync();

        await _watch.Received(1).DisposeAsync();
        page.Instance.Loads.ShouldBe(2);
    }

    [Fact]
    public async Task A_page_that_closes_ends_its_watch()
    {
        IRenderedComponent<Probe> page = Render<Probe>();
        await _watch.DidNotReceive().DisposeAsync();

        await page.Instance.DisposeAsync();

        await _watch.Received(1).DisposeAsync();
    }

    [Fact]
    public async Task A_run_read_again_loses_the_results_that_are_gone()
    {
        static LiveResult Result(int id) => new(id, "Calc.cs", id, "arith", "+ to -", "Killed", null);
        Navigation.NavigateTo("live/1");
        _data.LiveRunAsync("1").Returns(new LiveRunDetails(Run(), [Result(1), Result(2)]));
        IRenderedComponent<LiveRunPage> page = Render<LiveRunPage>(p => p.Add(x => x.Id, "1"));
        page.FindAll("tbody tr").Count.ShouldBe(2);

        _data.LiveRunAsync("1").Returns(new LiveRunDetails(Run(), [Result(3)]));
        await page.InvokeAsync(LastWatch<Func<Task>>(2));

        page.FindAll("tbody tr .where").Select(w => w.TextContent).ShouldBe(["Calc.cs:3"]);
    }

    [Fact]
    public void A_run_that_is_not_there_yet_has_a_title()
    {
        Navigation.NavigateTo("live/1");
        IRenderedComponent<LiveRunPage> page = Render<LiveRunPage>(p => p.Add(x => x.Id, "1"));

        Render(page.FindComponent<PageTitle>().Instance.ChildContent!).Markup.ShouldBe("Live run");
    }

    [Fact]
    public async Task News_during_a_read_waits_for_its_end_and_comes_once()
    {
        IRenderedComponent<Probe> page = Render<Probe>();
        page.Instance.Loading = new TaskCompletionSource();
        Task reading = page.InvokeAsync(LastWatch<Func<Task>>(2));
        await Tell(new LiveRunNews(Run(), []));
        page.Instance.News.ShouldBe(0);
        int rendered = page.RenderCount;

        page.Instance.Loading.SetResult();
        await reading;
        Assert.Multiple(
            () => page.Instance.News.ShouldBe(1),
            () => page.RenderCount.ShouldBeGreaterThan(rendered));

        await Tell(new LiveRunNews(Run(), []));
        page.Instance.News.ShouldBe(2);
    }

    [Theory]
    [InlineData(typeof(HttpRequestException))]
    [InlineData(typeof(InvalidOperationException))]
    [InlineData(typeof(TaskCanceledException))]
    [InlineData(typeof(TimeoutException))]
    public void A_page_that_gets_no_news_stays(Type failure)
    {
        _feed.WatchAsync(null, null!, null!).ReturnsForAnyArgs(Task.FromException<IAsyncDisposable>((Exception)Activator.CreateInstance(failure)!));
        IRenderedComponent<Probe> page = null!;

        Assert.Multiple(
            () => Should.NotThrow(() => page = Render<Probe>()),
            () => page.Instance.Loads.ShouldBe(1));
    }

    [Fact]
    public void An_error_nobody_expects_is_not_hidden()
    {
        _feed.WatchAsync(null, null!, null!).ReturnsForAnyArgs(Task.FromException<IAsyncDisposable>(new FormatException("a bug")));
        Should.Throw<FormatException>(() => Render<Probe>());
    }

    [Fact]
    public async Task A_page_that_closed_before_the_news_began_ends_them_and_reads_nothing()
    {
        var watching = new TaskCompletionSource<IAsyncDisposable>();
        _feed.WatchAsync(null, null!, null!).ReturnsForAnyArgs(watching.Task);
        IRenderedComponent<Probe> page = Render<Probe>();
        await page.Instance.DisposeAsync();
        await _watch.DidNotReceive().DisposeAsync();

        await page.InvokeAsync(() => watching.SetResult(_watch));

        await _watch.Received(1).DisposeAsync();
        page.Instance.Loads.ShouldBe(1);
    }

    [Fact]
    public async Task A_busy_page_asks_again_until_it_closes()
    {
        IRenderedComponent<Probe> page = Render<Probe>();
        page.Instance.IsBusy = true;
        page.WaitForAssertion(() => page.Instance.Loads.ShouldBe(3), TimeSpan.FromSeconds(20));

        await page.Instance.DisposeAsync();
        await Task.Delay(TimeSpan.FromSeconds(2.5), Xunit.TestContext.Current.CancellationToken);

        page.Instance.Loads.ShouldBe(3);
    }

    [Fact]
    public async Task A_closed_page_needs_no_finalizer()
    {
        int finalized = Finalizing.Count;
        await Finalizing.CreateAsync(dispose: false);
        await Finalizing.CreateAsync(dispose: true);
        for (int i = 0; i < 50 && Finalizing.Count == finalized; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        Assert.Multiple(
            () => Finalizing.Disposed.ShouldBe(0),
            () => Finalizing.Count.ShouldBe(finalized + 1));
    }

    [Fact]
    public async Task Home_reads_again_when_a_run_ends_and_not_for_one_that_goes_on()
    {
        IRenderedComponent<HomePage> page = Render<HomePage>();
        await Tell(new LiveRunNews(Run(), []));
        Assert.Multiple(
            () => page.FindAll("a.live").Count.ShouldBe(1),
            () => _data.ReceivedCalls().Count().ShouldBe(2));

        _data.HomeAsync().Returns(s_empty with { Projects = [new ProjectSummary("app", 1, 1, s_now, "main", "", 75)] });
        await Tell(new LiveRunNews(Run(LiveState.Ended), []));

        Assert.Multiple(
            () => page.Find("table a").TextContent.ShouldBe("app"),
            () => _data.ReceivedCalls().Count().ShouldBe(3));
    }

    [Theory]
    [InlineData(typeof(HomePage))]
    [InlineData(typeof(LiveRunsPage))]
    [InlineData(typeof(ProjectPage))]
    public async Task News_for_a_page_whose_data_did_not_come_changes_nothing(Type type)
    {
        Navigation.NavigateTo("projects/app");
        var home = new TaskCompletionSource<HomeData>();
        var project = new TaskCompletionSource<ProjectData>();
        _data.HomeAsync().Returns(home.Task);
        _data.ProjectAsync("app", null).Returns(project.Task);
        // Still beginning, so that the page does not read a second time.
        _feed.WatchAsync(null, null!, null!).ReturnsForAnyArgs(new TaskCompletionSource<IAsyncDisposable>().Task);
        IRenderedComponent<DynamicComponent> page = Render<DynamicComponent>(p => p.Add(x => x.Type, type));
        await Tell(new LiveRunNews(Run(), []));

        await page.InvokeAsync(() =>
        {
            home.SetException(new HttpRequestException("away"));
            project.SetException(new HttpRequestException("away"));
        });

        (await Renderer.UnhandledException.WaitAsync(TimeSpan.FromSeconds(20), Xunit.TestContext.Current.CancellationToken)).ShouldBeOfType<HttpRequestException>();
    }

    [Fact]
    public async Task A_project_reads_again_only_for_its_own_runs_that_end()
    {
        Navigation.NavigateTo("projects/app");
        _data.ProjectAsync("app", null).Returns(new ProjectData(s_info, [new VersionSummary("main", "", 90, 10, 3, s_now)], "main", [], null, []));
        Render<ProjectPage>();
        await _data.ReceivedWithAnyArgs(2).ProjectAsync(null!, null);

        await Tell(new LiveRunNews(Run(LiveState.Ended, "other"), []));
        await Tell(new LiveRunNews(Run(), []));
        await _data.ReceivedWithAnyArgs(2).ProjectAsync(null!, null);
        await Tell(new LiveRunNews(Run(LiveState.Ended), []));
        await _data.ReceivedWithAnyArgs(3).ProjectAsync(null!, null);
    }

    [Fact]
    public async Task A_project_that_is_gone_is_no_longer_shown()
    {
        Navigation.NavigateTo("projects/app");
        _data.ProjectAsync("app", null).Returns(new ProjectData(s_info, [], "main", [], null, []));
        IRenderedComponent<ProjectPage> page = Render<ProjectPage>();
        page.FindAll("h1").Count.ShouldBe(1);
        int notFound = 0;
        Navigation.OnNotFound += (_, _) => notFound++;

        _data.ProjectAsync("app", null).Returns(new ProjectData(s_info, [], null, [], null, []));
        await page.InvokeAsync(LastWatch<Func<Task>>(2));

        Assert.Multiple(
            () => page.FindAll("h1").ShouldBeEmpty(),
            () => notFound.ShouldBe(1));
    }

    [Theory]
    [InlineData(typeof(ProjectPage), "projects/")]
    [InlineData(typeof(ReportPage), "reports/app")]
    public void An_address_without_a_name_is_not_found_and_nothing_is_asked(Type type, string address)
    {
        int notFound = 0;
        Navigation.NavigateTo(address);
        Navigation.OnNotFound += (_, _) => notFound++;

        Render<DynamicComponent>(p => p.Add(x => x.Type, type));

        Assert.Multiple(
            () => notFound.ShouldBe(1),
            () => _data.ReceivedCalls().ShouldBeEmpty());
    }

    [Fact]
    public void A_page_that_gets_a_good_address_later_follows_the_news_then()
    {
        _data.ProjectAsync("app", null).Returns(new ProjectData(s_info, [], "main", [], null, []));
        Navigation.NavigateTo("projects/");
        IRenderedComponent<ProjectPage> page = Render<ProjectPage>();
        _feed.ReceivedCalls().ShouldBeEmpty();

        Navigation.NavigateTo("projects/app");
        page.Render();

        _feed.ReceivedCalls().Count().ShouldBe(1);
    }

    [Fact]
    public async Task A_live_run_that_is_forgotten_stays_on_the_page()
    {
        Navigation.NavigateTo("live/1");
        int notFound = 0;
        Navigation.OnNotFound += (_, _) => notFound++;
        IRenderedComponent<LiveRunPage> page = Render<LiveRunPage>(p => p.Add(x => x.Id, "1"));
        notFound.ShouldBe(2);
        await _data.Received(2).LiveRunAsync("1");

        // Not there at first: the page asks again, and once it has the run it does not.
        _data.LiveRunAsync("1").Returns(new LiveRunDetails(Run(), []));
        page.Render();
        page.Render();
        page.FindAll("h1").Count.ShouldBe(1);
        await _data.Received(3).LiveRunAsync("1");

        _data.LiveRunAsync("1").Returns((LiveRunDetails?)null);
        await page.InvokeAsync(LastWatch<Func<Task>>(2));
        Assert.Multiple(
            () => page.FindAll("h1").Count.ShouldBe(1),
            () => notFound.ShouldBe(2));
        await _data.Received(1).HomeAsync(); // the settings are asked for once
    }

    [Fact]
    public async Task A_refused_action_does_not_read_the_project_again()
    {
        Navigation.NavigateTo("projects/app");
        var added = new AddedProject("app", true, "https://github.com/acme/app", "", "", "", null, null, 0, null, null, null, null, null);
        _data.ProjectAsync("app", null).Returns(new ProjectData(s_info, [], null, [], added, []));
        _data.ActAsync("", "app", ProjectAction.Check).Returns(new ActionResult(401, null, "Wrong key."), new ActionResult(200, "app", null));
        IRenderedComponent<ProjectPage> page = Render<ProjectPage>();

        page.Find("form").Submit();
        await _data.ReceivedWithAnyArgs(2).ProjectAsync(null!, null);
        page.Find("form").Submit();

        await _data.ReceivedWithAnyArgs(3).ProjectAsync(null!, null);
        Navigation.Uri.ShouldEndWith("/projects/app");
    }

    private class Probe : PageBase
    {
        [Parameter]
        public string? Run { get; set; }

        public int Loads { get; private set; }

        public int News { get; private set; }

        public bool IsBusy { get; set; }

        public TaskCompletionSource? Loading { get; set; }

        protected override string? WatchedRun => Run;

        protected override bool Busy => IsBusy;

        protected override Task LoadAsync()
        {
            Loads++;
            return Loading?.Task ?? Task.CompletedTask;
        }

        protected override Task OnNewsAsync(LiveRunNews news)
        {
            News++;
            return Task.CompletedTask;
        }
    }

    private sealed class Finalizing : Probe
    {
        private bool _disposed;

        public static int Count { get; private set; }

        /// <summary>How many were finalized though they had been disposed.</summary>
        public static int Disposed { get; private set; }

        ~Finalizing()
        {
            Count++;
            Disposed += _disposed ? 1 : 0;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static async Task CreateAsync(bool dispose)
        {
            var page = new Finalizing();
            if (dispose)
            {
                page._disposed = true;
                await page.DisposeAsync();
            }
        }
    }
}
