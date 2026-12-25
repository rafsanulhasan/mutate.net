using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using MutateNet.Core;

namespace MutateNet.Dashboard.Tests;

/// <summary>Runs that are shown while they go on.</summary>
public sealed class LiveTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 24, 0, 0, 0, TimeSpan.Zero);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static LiveRunStart Start(string id = "1", string project = "app", int minute = 0) => new(id, project, "main", null, "1.0.0", s_now.AddMinutes(minute));

    private static LiveResult Result(int id, string status = "Killed") => new(id, "Calc.cs", 3, "arith", "+ to -", status, null);

    private static LiveRunUpdate Update(params LiveResult[] results) => new("1", "testing", 1, 4, LiveCounts.None with { Killed = 1, Pending = 3 }, results);

    [Fact]
    public void Only_the_connection_that_began_a_run_changes_it()
    {
        var runs = new LiveRuns(TimeProvider.System);
        var news = new List<LiveRunNews>();
        runs.Changed += news.Add;
        Assert.True(runs.Start(Start(), "a"));

        runs.Update(Update(Result(1)), "b");
        runs.End(new LiveRunEnd("1", 0), "b");
        Assert.Single(news);
        runs.Update(Update(Result(1)), "a");
        runs.End(new LiveRunEnd("1", 3), "a");
        runs.Update(Update(Result(2)), "a");

        LiveRunDetails run = runs.Get("1")!;
        Assert.Equal((LiveState.Ended, 3, "testing", 1, 4, false), (run.View.State, run.View.ExitCode, run.View.Phase, run.View.Done, run.View.ToTest, run.View.Active));
        Assert.Equal([Result(1)], run.Results);
        Assert.Equal(3, news.Count);
        Assert.False(runs.Start(Start(), "a"));
        Assert.False(runs.Start(Start(project: "other"), "a"));
    }

    [Fact]
    public async Task A_run_that_lost_its_connection_can_come_back()
    {
        var runs = new LiveRuns(new Hurry());
        runs.Start(Start(), "a");
        Task gone = runs.DisconnectedAsync("a");
        await gone;
        Assert.Equal(LiveState.Lost, runs.Get("1")!.View.State);

        Assert.True(runs.Start(Start(), "b"));
        await runs.DisconnectedAsync("a");
        Assert.Equal(LiveState.Running, runs.Get("1")!.View.State);
    }

    [Fact]
    public void The_newest_run_is_first_and_survivors_are_kept()
    {
        var runs = new LiveRuns(TimeProvider.System);
        runs.Start(Start(), "a");
        runs.Start(Start("2", minute: 1), "a");
        Assert.Equal(["2", "1"], runs.List().Select(r => r.Run.Id));

        runs.Update(Update([Result(1, "Survived"), Result(2), .. Enumerable.Range(3, 500).Select(i => Result(i))]), "a");
        Assert.Equal([1, .. Enumerable.Range(3, 500)], runs.Get("1")!.Results.Select(r => r.Id));
    }

    [Fact]
    public void A_run_keeps_its_latest_results_and_not_all_of_them()
    {
        var runs = new LiveRuns(TimeProvider.System);
        runs.Start(Start(), "a");

        runs.Update(Update([.. Enumerable.Range(1, 20_002).Select(i => Result(i, "Survived"))]), "a");

        IReadOnlyList<LiveResult> kept = runs.Get("1")!.Results;
        Assert.Equal((20_000, 3, 20_002), (kept.Count, kept[0].Id, kept[^1].Id));
    }

    [Fact]
    public void Runs_that_ended_an_hour_ago_or_are_too_many_are_forgotten()
    {
        var clock = new Still();
        var runs = new LiveRuns(clock);
        for (int i = 0; i < 51; i++)
        {
            clock.Now = s_now.AddSeconds(i);
            Assert.True(runs.Start(Start($"{i}", minute: i), "a"));
            runs.End(new LiveRunEnd($"{i}", 0), "a");
        }

        // The first is one too many.
        Assert.Equal(Enumerable.Range(1, 50).Reverse().Select(i => $"{i}"), runs.List().Select(r => r.Run.Id));
        clock.Now = s_now.AddSeconds(49) + TimeSpan.FromHours(1);
        Assert.Equal(["50", "49"], runs.List().Select(r => r.Run.Id));
        runs.Start(Start("new"), "a");
        clock.Now = s_now.AddDays(1);
        Assert.Equal(["new"], runs.List().Select(r => r.Run.Id));
    }

    [Fact]
    public async Task There_is_an_end_to_the_runs_at_once()
    {
        await using TestDashboard dashboard = await TestDashboard.StartAsync();
        LiveRuns runs = dashboard.App.Services.GetRequiredService<LiveRuns>();
        for (int i = 0; i < 49; i++)
        {
            runs.Start(Start($"{i}"), "a");
        }

        await using HubConnection run = Connect(dashboard, TestDashboard.GlobalKey);
        await run.StartAsync(Token);
        await run.InvokeAsync(LiveRun.Start, Start("last"), Token);

        HubException refused = await Assert.ThrowsAsync<HubException>(() => run.InvokeAsync(LiveRun.Start, Start("more"), Token));
        Assert.EndsWith("too many runs at once.", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task News_for_a_page_that_has_closed_does_not_stop_the_rest()
    {
        var runs = new LiveRuns(TimeProvider.System);
        var news = System.Threading.Channels.Channel.CreateUnbounded<LiveRunNews>();
        int calls = 0;
        await using IAsyncDisposable watch = await new ServerLiveFeed(runs).WatchAsync("1", n =>
        {
            ObjectDisposedException.ThrowIf(++calls == 1, this);
            news.Writer.TryWrite(n);
            return Task.CompletedTask;
        }, () => Task.CompletedTask);

        runs.Start(Start(), "a");
        runs.Start(Start("2"), "a");
        runs.Update(Update(Result(1)), "a");

        // The second run is not the one it watches.
        Assert.Equal([Result(1)], (await news.Reader.ReadAsync(Token)).Results);
    }

    private sealed class Still : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = s_now;

        public override DateTimeOffset GetUtcNow() => Now;
    }

    [Fact]
    public async Task Results_get_from_a_run_to_a_page_through_the_hub()
    {
        await using TestDashboard dashboard = await TestDashboard.StartAsync();
        await using HubConnection page = Connect(dashboard, null);
        await using HubConnection run = Connect(dashboard, TestDashboard.GlobalKey);
        var news = System.Threading.Channels.Channel.CreateUnbounded<LiveRunNews>();
        page.On<LiveRunNews>(LiveFeed.News, n => news.Writer.TryWrite(n));
        await page.StartAsync(Token);
        await page.InvokeAsync(LiveFeed.Watch, "1", Token);
        await run.StartAsync(Token);

        await run.InvokeAsync(LiveRun.Start, Start(), Token);
        await run.InvokeAsync(LiveRun.Update, Update(Result(1)), Token);
        await run.InvokeAsync(LiveRun.End, new LiveRunEnd("1", 0), Token);

        Assert.Equal(LiveState.Running, (await news.Reader.ReadAsync(Token)).View.State);
        Assert.Equal([Result(1)], (await news.Reader.ReadAsync(Token)).Results);
        Assert.Equal(LiveState.Ended, (await news.Reader.ReadAsync(Token)).View.State);
        Assert.Contains("\"exitCode\":0", (await dashboard.GetAsync("/api/live/1")).Text, StringComparison.Ordinal);
        Assert.Contains("Open the report", (await dashboard.GetAsync("/live/1")).Text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null, "app", "missing or invalid upload key for app.")]
    [InlineData("wrong", "app", "missing or invalid upload key for app.")]
    [InlineData(TestDashboard.ProjectKey, "app", "missing or invalid upload key for app.")]
    [InlineData(TestDashboard.GlobalKey, "", "the project, the version or the module is missing or too long.")]
    public async Task A_run_needs_the_key_of_its_project(string? key, string project, string problem)
    {
        await using TestDashboard dashboard = await TestDashboard.StartAsync();
        await using HubConnection run = Connect(dashboard, key);
        await run.StartAsync(Token);

        HubException refused = await Assert.ThrowsAsync<HubException>(() => run.InvokeAsync(LiveRun.Start, Start(project: project), Token));

        Assert.EndsWith(problem, refused.Message, StringComparison.Ordinal);
        Assert.Equal("[]", (await dashboard.GetAsync("/api/live")).Text);
    }

    private static HubConnection Connect(TestDashboard dashboard, string? key) =>
        new HubConnectionBuilder().WithUrl("http://localhost/" + LiveRun.HubPath, options =>
        {
            options.Transports = HttpTransportType.LongPolling;
            options.HttpMessageHandlerFactory = _ => dashboard.App.GetTestServer().CreateHandler();
            if (key is not null)
            {
                options.Headers[DashboardApp.ApiKeyHeader] = key;
            }
        }).Build();

    /// <summary>A clock whose timers are due at once.</summary>
    private sealed class Hurry : TimeProvider
    {
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) =>
            System.CreateTimer(callback, state, TimeSpan.Zero, period);
    }
}
