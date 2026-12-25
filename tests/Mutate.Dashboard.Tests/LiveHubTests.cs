using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Connections.Features;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.SignalR;
using MutateNet.Core;

namespace MutateNet.Dashboard.Tests;

/// <summary>The hub, the queues behind it and what the runs tell them, call by call.</summary>
public sealed class LiveHubTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 25, 0, 0, 0, TimeSpan.Zero);
    private readonly TimeProvider _time = Substitute.For<TimeProvider>();
    private readonly LiveRuns _runs;
    private readonly List<LiveRunNews> _news = [];

    public LiveHubTests()
    {
        _time.GetUtcNow().Returns(s_now);
        _runs = new LiveRuns(_time);
        _runs.Changed += _news.Add;
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static LiveRunStart Start(string id = "1", string? module = null) => new(id, "app", "main", module, "1.0.0", s_now);

    private static LiveResult Result(int id) => new(id, "Calc.cs", 3, "arith", "+ to -", "Killed", null);

    private static LiveRunUpdate Update(params LiveResult[] results) => new("1", "testing", 1, 4, LiveCounts.None, results);

    /// <summary>What listens to the runs besides this test.</summary>
    private int Listeners => ((Delegate)typeof(LiveRuns).GetField("Changed", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(_runs)!).GetInvocationList().Length - 1;

    private LiveHub Hub(string connection = "a", string key = "secret")
    {
        var http = new DefaultHttpContext();
        http.Request.Headers["X-Api-Key"] = key;
        IHttpContextFeature feature = Substitute.For<IHttpContextFeature>();
        feature.HttpContext.Returns(http);
        var features = new FeatureCollection();
        features.Set(feature);
        HubCallerContext context = Substitute.For<HubCallerContext>();
        context.ConnectionId.Returns(connection);
        context.Features.Returns(features);
        return new LiveHub(_runs, new ApiKeyValidator(new DashboardOptions { ApiKeys = ["secret"] })) { Context = context };
    }

    [Theory]
    [InlineData(64, 512, true)]
    [InlineData(65, 512, false)]
    [InlineData(0, 512, false)]
    [InlineData(64, 513, false)]
    public void Names_have_a_longest_length(int id, int module, bool good)
    {
        using LiveHub hub = Hub();
        void Begin() => hub.StartRun(Start(new string('i', id), new string('m', module)));

        if (good)
        {
            Should.NotThrow(Begin);
        }
        else
        {
            Should.Throw<HubException>(Begin).Message.ShouldBe("the project, the version or the module is missing or too long.");
        }

        _runs.List().Count.ShouldBe(good ? 1 : 0);
    }

    [Fact]
    public async Task A_connection_that_ends_leaves_its_runs_waiting()
    {
        using LiveHub hub = Hub(), other = Hub("b");
        hub.StartRun(Start());

        await Should.NotThrowAsync(() => other.OnDisconnectedAsync(null));
        _runs.Get("1")!.View.State.ShouldBe(LiveState.Running);
        await Should.NotThrowAsync(() => hub.OnDisconnectedAsync(null));

        _runs.Get("1")!.View.State.ShouldBe(LiveState.Waiting);
    }

    [Fact]
    public async Task Those_who_watch_a_run_are_not_those_who_watch_all()
    {
        using LiveHub hub = Hub();
        hub.Groups = Substitute.For<IGroupManager>();

        await hub.WatchAsync(null);
        await hub.WatchAsync("all");

        await hub.Groups.Received(1).AddToGroupAsync("a", "all", Arg.Any<CancellationToken>());
        await hub.Groups.Received(1).AddToGroupAsync("a", "run all", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task The_news_goes_to_those_who_watch_until_the_dashboard_stops()
    {
        IHubContext<LiveHub> hub = Substitute.For<IHubContext<LiveHub>>();
        var sent = System.Threading.Channels.Channel.CreateUnbounded<(string Group, LiveRunNews News)>();
        hub.Clients.Group(Arg.Any<string>()).Returns(call =>
        {
            string group = call.Arg<string>();
            IClientProxy proxy = Substitute.For<IClientProxy>();
            proxy.SendCoreAsync(LiveFeed.News, Arg.Do<object?[]>(a => sent.Writer.TryWrite((group, (LiveRunNews)a[0]!))), Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);
            return proxy;
        });
        using var broadcast = new LiveBroadcast(_runs, hub);
        await broadcast.StartAsync(Token);
        for (int i = 0; i < 400 && Listeners == 0; i++)
        {
            await Task.Delay(25, Token);
        }

        _runs.Start(Start(), "a");
        _runs.Update(Update(Result(1)), "a");
        var all = new List<(string Group, LiveRunNews News)>();
        for (int i = 0; i < 4; i++)
        {
            all.Add(await sent.Reader.ReadAsync(Token));
        }

        await Should.NotThrowAsync(() => broadcast.StopAsync(Token));
        Assert.Multiple(
            () => all.Select(s => s.Group).ShouldBe(["run 1", "all", "run 1", "all"]),
            () => all.Select(s => s.News.Results.Count).ShouldBe([0, 0, 1, 0]),
            () => broadcast.ExecuteTask!.Status.ShouldBe(TaskStatus.RanToCompletion),
            () => Listeners.ShouldBe(0));
    }

    [Fact]
    public async Task A_reader_that_is_far_behind_misses_the_oldest_news()
    {
        System.Threading.Channels.Channel<LiveRunNews> queue = LiveQueue.Create();
        for (int i = 0; i <= LiveQueue.Length; i++)
        {
            queue.Writer.TryWrite(new LiveRunNews(null!, [Result(i)])).ShouldBeTrue();
        }

        (await queue.Reader.ReadAsync(Token)).Results.ShouldBe([Result(1)]);
        queue.Reader.Count.ShouldBe(LiveQueue.Length - 1);
    }

    [Fact]
    public async Task A_page_on_the_server_gets_results_only_of_the_run_it_is_about_until_it_closes()
    {
        var one = System.Threading.Channels.Channel.CreateUnbounded<LiveRunNews>();
        var all = System.Threading.Channels.Channel.CreateUnbounded<LiveRunNews>();
        var feed = new ServerLiveFeed(_runs);
        IAsyncDisposable watchOne = await feed.WatchAsync("1", n => { one.Writer.TryWrite(n); return Task.CompletedTask; }, () => Task.CompletedTask);
        IAsyncDisposable watchAll = await feed.WatchAsync(null, n => { all.Writer.TryWrite(n); return Task.CompletedTask; }, () => Task.CompletedTask);
        Listeners.ShouldBe(2);

        _runs.Start(Start("2"), "a");
        _runs.Start(Start(), "a");
        _runs.Update(Update(Result(1)), "a");

        await Assert.MultipleAsync(
            async () => (await one.Reader.ReadAsync(Token)).View.Run.Id.ShouldBe("1"),
            async () => (await one.Reader.ReadAsync(Token)).Results.ShouldBe([Result(1)]),
            async () => (await all.Reader.ReadAsync(Token)).View.Run.Id.ShouldBe("2"),
            async () => (await all.Reader.ReadAsync(Token)).View.Run.Id.ShouldBe("1"),
            async () => (await all.Reader.ReadAsync(Token)).Results.ShouldBeEmpty());
        await watchOne.DisposeAsync();
        await watchAll.DisposeAsync();
        Listeners.ShouldBe(0);
    }

    [Fact]
    public void Only_an_update_has_results()
    {
        _runs.Start(Start(), "a");
        _runs.Update(Update(Result(1), Result(2)), "a");
        _runs.Start(Start(), "b");
        _ = _runs.DisconnectedAsync("b");
        _runs.Start(Start(), "b");
        _runs.End(new LiveRunEnd("1", 0), "b");

        Assert.Multiple(
            () => _news.Select(n => n.Results.Count).ShouldBe([0, 2, 0, 0, 0, 0]),
            () => _news.Select(n => n.View.State).ShouldBe([LiveState.Running, LiveState.Running, LiveState.Running, LiveState.Waiting, LiveState.Running, LiveState.Ended]),
            () => _news[0].View.Phase.ShouldBe("starting"));
    }

    [Fact]
    public void A_connection_without_runs_is_not_waited_for_and_one_with_a_run_is()
    {
        _runs.Start(Start(), "a");

        Assert.Multiple(
            () => _runs.DisconnectedAsync("b").IsCompleted.ShouldBeTrue(),
            () => _runs.DisconnectedAsync("a").IsCompleted.ShouldBeFalse(),
            () => _runs.Get("1")!.View.State.ShouldBe(LiveState.Waiting),
            () => _time.Received(1).CreateTimer(Arg.Any<TimerCallback>(), Arg.Any<object?>(), LiveRuns.Patience, Arg.Any<TimeSpan>()));
    }

    [Fact]
    public void A_new_run_makes_the_dashboard_forget_old_ones()
    {
        _runs.Start(Start(), "a");
        _runs.End(new LiveRunEnd("1", 0), "a");
        _time.GetUtcNow().Returns(s_now.AddHours(1).AddTicks(1));

        _runs.Start(Start("2"), "a");

        _runs.Get("1").ShouldBeNull();
    }

    [Fact]
    public void There_are_at_most_fifty_runs_at_once()
    {
        for (int i = 0; i < 50; i++)
        {
            _runs.Start(Start($"{i}"), "a").ShouldBeTrue();
        }

        _runs.Start(Start("more"), "a").ShouldBeFalse();
        _runs.End(new LiveRunEnd("0", 0), "a");
        _runs.Start(Start("more"), "a").ShouldBeTrue();
    }
}
