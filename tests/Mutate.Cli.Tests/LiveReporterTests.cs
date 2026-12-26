using System.Collections.Concurrent;
using MutateNet.Core;
using static MutateNet.Cli.Tests.Fakes;

namespace MutateNet.Cli.Tests;

/// <summary>Runs shown on a dashboard while they go on, with a fake dashboard.</summary>
public sealed class LiveReporterTests : IDisposable
{
    private readonly CliSandbox _cli = new();
    private readonly FakeDashboard _dashboard = new();
    private readonly ConcurrentQueue<string> _warnings = [];

    public LiveReporterTests()
    {
        _cli.Host = _cli.Host with { LiveConnection = _dashboard.Connect, Http = () => new HttpClient(new NoNetwork()) };
        _cli.WriteShop();
    }

    public void Dispose() => _cli.Dispose();

    private static readonly TimeSpan s_never = TimeSpan.FromHours(1);

    private LiveReporter Reporter(TimeSpan? interval = null, TimeSpan? retry = null, TimeSpan? lastWords = null) =>
        new(new LiveRunStart("1", "app", "main", null, "1", DateTimeOffset.UnixEpoch), _dashboard.Connection, _warnings.Enqueue,
            new LiveTimes(interval ?? TimeSpan.Zero, retry ?? TimeSpan.FromSeconds(5), lastWords ?? TimeSpan.FromSeconds(30)));

    [Fact]
    public void It_waits_a_quarter_of_a_second_between_updates_and_five_for_a_dashboard_that_is_away() =>
        LiveTimes.Default.ShouldBe(new LiveTimes(Interval: TimeSpan.FromSeconds(0.25), Retry: TimeSpan.FromSeconds(5), LastWords: TimeSpan.FromSeconds(5)));

    [Fact]
    public async Task What_it_is_told_reaches_the_dashboard_while_the_run_goes_on()
    {
        // Connected already: the run begins with a start all the same.
        _dashboard.IsConnected = true;
        LiveReporter reporter = Reporter();
        (await _dashboard.GetAsync(m => m is LiveRunUpdate)).ShouldBeOfType<LiveRunUpdate>().Phase.ShouldBe("starting");

        reporter.Phase("testing");
        await _dashboard.GetAsync(m => m is LiveRunUpdate { Phase: "testing" });
        reporter.Mutants([Mutant(1, MutantStatus.Killed)]);
        await _dashboard.GetAsync(m => m is LiveRunUpdate { Counts.Killed: 1 });
        reporter.Report(new SchedulerProgress(1, 1, Mutant(1, MutantStatus.Killed)));
        await _dashboard.GetAsync(m => m is LiveRunUpdate { Results.Count: 1 });
        reporter.NextPart(1);
        reporter.Mutants([Mutant(1, MutantStatus.Survived)]);
        await _dashboard.GetAsync(m => m is LiveRunUpdate { Counts: { Killed: 1, Survived: 1 } });
        await Should.NotThrowAsync(() => reporter.EndAsync(2));
        await Should.NotThrowAsync(() => reporter.DisposeAsync().AsTask());

        Assert.Multiple(
            () => _dashboard.Sent.First().ShouldBeOfType<LiveRunStart>(),
            () => _dashboard.Sent.OfType<LiveRunStart>().Count().ShouldBe(1),
            () => _dashboard.Sent.OfType<LiveRunEnd>().ShouldBe([new LiveRunEnd("1", 2)]),
            () => _warnings.ShouldBeEmpty());
        await _dashboard.Connection.DidNotReceive().ConnectAsync(Arg.Any<CancellationToken>());
        // Once, although it ended the run already.
        await _dashboard.Connection.Received(1).DisposeAsync();
    }

    [Fact]
    public async Task News_wait_for_the_interval_or_the_end_of_the_run()
    {
        LiveReporter reporter = Reporter(interval: s_never);
        await _dashboard.GetAsync(m => m is LiveRunUpdate);
        reporter.Phase("testing");
        await Task.Delay(200, TestContext.Current.CancellationToken);
        int before = _dashboard.Sent.Count;

        await Should.NotThrowAsync(() => reporter.EndAsync(0));

        Assert.Multiple(
            () => before.ShouldBe(2),
            () => _dashboard.Sent.OfType<LiveRunUpdate>().Select(u => u.Phase).ShouldBe(["starting", "testing"]),
            () => _dashboard.Sent.Last().ShouldBe(new LiveRunEnd("1", 0)));
        await _dashboard.Connection.Received(1).ConnectAsync(Arg.Any<CancellationToken>());
    }

    /// <summary>Also a call that was cancelled, such as one that took too long.</summary>
    [Fact]
    public async Task It_tries_again_after_a_while_and_warns_once()
    {
        _dashboard.Fail = n => n < 3 ? new OperationCanceledException("late") : null;
        LiveReporter reporter = Reporter(retry: TimeSpan.FromMilliseconds(100));
        long start = System.Diagnostics.Stopwatch.GetTimestamp();
        await _dashboard.GetAsync(m => m is LiveRunUpdate);
        TimeSpan elapsed = System.Diagnostics.Stopwatch.GetElapsedTime(start);
        await Should.NotThrowAsync(() => reporter.EndAsync(0));

        Assert.Multiple(
            () => elapsed.ShouldBeGreaterThan(TimeSpan.FromMilliseconds(250)),
            () => _warnings.ShouldHaveSingleItem().ShouldBe("the dashboard does not get live results, trying again every 0 seconds: late"));
        await _dashboard.Connection.Received(4).ConnectAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task At_the_end_it_tries_once_more_only()
    {
        _dashboard.Fail = _ => new IOException("away");
        LiveReporter reporter = Reporter(retry: s_never);
        await _dashboard.Failed.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        await Task.Delay(100, TestContext.Current.CancellationToken);

        await Should.NotThrowAsync(() => reporter.EndAsync(0).WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken));

        Assert.Multiple(
            () => _warnings.ShouldHaveSingleItem().ShouldBe("the dashboard does not get live results, trying again every 3600 seconds: away"),
            () => _dashboard.Sent.ShouldBeEmpty());
        await _dashboard.Connection.Received(2).ConnectAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task It_says_what_happens_and_leaves_nothing_out()
    {
        LiveReporter reporter = Reporter();
        Mutant[] mutants = [.. Enumerable.Range(1, 250).Select(i => Mutant(i, i % 5 == 0 ? MutantStatus.Survived : MutantStatus.Killed))];
        reporter.Phase(new string('x', 400));
        reporter.Mutants(mutants);
        foreach (Mutant mutant in mutants)
        {
            reporter.Report(new SchedulerProgress(mutant.Id, mutants.Length, mutant));
        }

        await Should.NotThrowAsync(() => reporter.EndAsync(3));

        LiveRunUpdate[] updates = [.. _dashboard.Sent.OfType<LiveRunUpdate>()];
        Assert.Multiple(
            () => _dashboard.Sent.First().ShouldBeOfType<LiveRunStart>().Id.ShouldBe("1"),
            () => _dashboard.Sent.Last().ShouldBe(new LiveRunEnd("1", 3)),
            () => updates.SelectMany(u => u.Results).Select(r => r.Id).ShouldBe(Enumerable.Range(1, 250)),
            () => updates.ShouldAllBe(u => u.Results.Count <= LiveRun.MaxResults),
            () => (updates[^1].Done, updates[^1].ToTest, updates[^1].Counts.Killed, updates[^1].Counts.Survived, updates[^1].Phase).ShouldBe((250, 250, 200, 50, new string('x', 300) + "…")),
            () => _warnings.ShouldBeEmpty());
        await _dashboard.Connection.Received(1).DisposeAsync();
    }

    /// <summary>The results wait until the end of the run, so that the first of several updates knows the exit code already.</summary>
    [Fact]
    public async Task The_end_comes_after_the_last_of_the_results()
    {
        LiveReporter reporter = Reporter(interval: s_never);
        await _dashboard.GetAsync(m => m is LiveRunUpdate);
        reporter.Phase(new string('x', 300));
        foreach (int id in Enumerable.Range(1, 250))
        {
            reporter.Report(new SchedulerProgress(id, 250, Mutant(id, MutantStatus.Killed)));
        }

        await Should.NotThrowAsync(() => reporter.EndAsync(0));

        LiveRunUpdate[] updates = [.. _dashboard.Sent.OfType<LiveRunUpdate>()];
        Assert.Multiple(
            () => updates.Sum(u => u.Results.Count).ShouldBe(250),
            () => updates[^1].Phase.ShouldBe(new string('x', 300)),
            () => _dashboard.Sent.Last().ShouldBe(new LiveRunEnd("1", 0)));
    }

    [Fact]
    public async Task The_next_projects_add_to_what_was_and_move_their_ids_up()
    {
        LiveReporter reporter = Reporter();
        reporter.Report(new SchedulerProgress(1, 2, Mutant(1, MutantStatus.Killed)));
        reporter.Report(new SchedulerProgress(2, 2, Mutant(2, MutantStatus.Killed)));
        reporter.NextPart(2);
        reporter.Report(new SchedulerProgress(1, 3, Mutant(1, MutantStatus.Survived)));

        await Should.NotThrowAsync(() => reporter.EndAsync(0));

        LiveRunUpdate[] updates = [.. _dashboard.Sent.OfType<LiveRunUpdate>()];
        Assert.Multiple(
            () => updates.SelectMany(u => u.Results).Select(r => r.Id).ShouldBe([1, 2, 3]),
            () => (updates[^1].Done, updates[^1].ToTest).ShouldBe((3, 5)));
    }

    [Fact]
    public async Task After_a_lost_connection_it_begins_again_and_repeats_what_did_not_arrive()
    {
        _dashboard.Fail = n => n == 1 ? new IOException("gone") : null; // the first update
        LiveReporter reporter = Reporter();
        reporter.Report(new SchedulerProgress(1, 1, Mutant(1, MutantStatus.Killed)));
        await _dashboard.Failed.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        await Should.NotThrowAsync(() => reporter.EndAsync(0));

        Assert.Multiple(
            () => _warnings.ShouldHaveSingleItem().ShouldBe("the dashboard does not get live results, trying again every 5 seconds: gone"),
            () => _dashboard.Sent.OfType<LiveRunStart>().Count().ShouldBe(2),
            () => _dashboard.Sent.OfType<LiveRunUpdate>().SelectMany(u => u.Results).ShouldHaveSingleItem().Id.ShouldBe(1),
            () => _dashboard.Sent.Last().ShouldBeOfType<LiveRunEnd>());
    }

    [Fact]
    public async Task A_dashboard_that_refuses_is_left_alone()
    {
        _dashboard.Fail = _ => new LiveRefusedException("no.");
        LiveReporter reporter = Reporter();
        reporter.Phase("testing");
        await Should.NotThrowAsync(() => reporter.EndAsync(0));

        Assert.Multiple(
            () => _warnings.ShouldHaveSingleItem().ShouldBe("the dashboard does not show this run live: no."),
            () => _dashboard.Sent.ShouldBeEmpty());
    }

    [Fact]
    public async Task A_dashboard_that_hangs_holds_the_run_up_for_seconds_only()
    {
        _dashboard.Hangs = true;
        LiveReporter reporter = Reporter(lastWords: TimeSpan.FromSeconds(0.2));
        await Task.Delay(100, TestContext.Current.CancellationToken);

        await Should.NotThrowAsync(() => reporter.EndAsync(0).WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken));

        Assert.Multiple(
            () => _dashboard.Sent.ShouldBeEmpty(),
            () => _warnings.ShouldBeEmpty());
        await _dashboard.Connection.Received(1).DisposeAsync();
    }

    [Theory]
    [InlineData(System.Net.HttpStatusCode.NotFound, true)]
    [InlineData(System.Net.HttpStatusCode.BadGateway, false)]
    public async Task A_dashboard_without_the_live_view_is_too_old(System.Net.HttpStatusCode answer, bool old)
    {
        using var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        await using var connection = new SignalRLiveConnection($"http://{listener.LocalEndpoint}/", "key", LiveTransport.Http);
        Task connecting = connection.ConnectAsync(TestContext.Current.CancellationToken);
        using (System.Net.Sockets.TcpClient client = await listener.AcceptTcpClientAsync(TestContext.Current.CancellationToken))
        {
            System.Net.Sockets.NetworkStream stream = client.GetStream();
            (await stream.ReadAsync(new byte[4096], TestContext.Current.CancellationToken)).ShouldNotBe(0);
            await stream.WriteAsync(System.Text.Encoding.ASCII.GetBytes($"HTTP/1.1 {(int)answer} No\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"), TestContext.Current.CancellationToken);
            Exception failed = await Should.ThrowAsync<Exception>(() => connecting);

            Assert.Multiple(
                () => (failed as LiveRefusedException)?.Message.ShouldBe("it has no live view: update it to preview8 or later."),
                () => (failed as HttpRequestException)?.StatusCode.ShouldBe(answer),
                () => (failed is LiveRefusedException).ShouldBe(old),
                () => (failed is HttpRequestException).ShouldBe(!old));
        }

        connection.IsConnected.ShouldBeFalse();
    }

    [Theory]
    [InlineData("", "", null, null)]
    [InlineData("--dashboard-live", "", null, "Auto")]
    [InlineData("--dashboard-live --dashboard-live-transport http", "", null, "Http")]
    [InlineData("--dashboard-live-transport websocket", "", null, null)]
    [InlineData("", "\"live\": true, \"liveTransport\": \"websocket\"", null, "WebSocket")]
    [InlineData("--dashboard-live-transport SignalR", "\"live\": true, \"liveTransport\": \"http\"", "0", "Auto")]
    [InlineData("--no-dashboard-live", "\"live\": true", "1", null)]
    [InlineData("", "", "1", "Auto")]
    [InlineData("", "", " TRUE ", "Auto")]
    [InlineData("", "", "0", null)]
    [InlineData("", "\"live\": false", "1", null)]
    public async Task It_is_on_when_the_command_line_the_config_or_the_variable_says_so(string options, string config, string? variable, string? transport)
    {
        _cli.Write("mutate.json", $$"""{ "dashboard": { "baseUrl": "https://d", "project": "p", "version": "v", "module": "m"{{(config.Length > 0 ? ", " + config : "")}} } }""");
        _cli.Variables[DashboardReporter.ApiKeyVariable] = " key ";
        if (variable is not null)
        {
            _cli.Variables[DashboardReporter.LiveVariable] = variable;
        }

        (int exit, _, string error) = await _cli.RunAsync(["--project", "src/Shop/Shop.csproj", .. options.Split(' ', StringSplitOptions.RemoveEmptyEntries)]);

        Assert.Multiple(
            () => exit.ShouldBe(0),
            () => _dashboard.Connected.ShouldBe(transport is null ? null : ("https://d", "key", transport)));
        if (transport is null)
        {
            error.ShouldBeEmpty();
            return;
        }

        // Live also uploads the report at the end, which the page needs.
        LiveRunStart start = _dashboard.Sent.First().ShouldBeOfType<LiveRunStart>();
        Assert.Multiple(
            () => error.ShouldStartWith("warning: dashboard upload to https://d for p v failed", Case.Sensitive),
            () => (start.Project, start.Version, start.Module).ShouldBe(("p", "v", "m")),
            () => _dashboard.Sent.OfType<LiveRunUpdate>().Last().Counts.Killed.ShouldBe(1),
            () => _dashboard.Sent.Last().ShouldBe(new LiveRunEnd(start.Id, 0)));
    }

    [Fact]
    public async Task Without_a_key_it_only_says_what_the_upload_misses()
    {
        (int exit, _, string error) = await _cli.RunAsync("--project", "src/Shop/Shop.csproj", "--dashboard-live", "--dashboard-url", "https://d", "--dashboard-project", "p", "--dashboard-version", "v");

        Assert.Multiple(
            () => exit.ShouldBe(0),
            () => error.Split('\n', StringSplitOptions.RemoveEmptyEntries).ShouldHaveSingleItem().ShouldContain(DashboardReporter.ApiKeyVariable, Case.Sensitive),
            () => _dashboard.Connected.ShouldBeNull());
    }

    [Fact]
    public async Task A_run_that_breaks_down_still_ends_on_the_dashboard()
    {
        _cli.Module.Build = _ => throw new NotSupportedException("Something nobody thought of.");
        _cli.Variables[DashboardReporter.ApiKeyVariable] = "key";

        NotSupportedException failure = await Should.ThrowAsync<NotSupportedException>(RunLiveAsync);

        Assert.Multiple(
            () => failure.Message.ShouldBe("Something nobody thought of."),
            () => _dashboard.Sent.Last().ShouldBeOfType<LiveRunEnd>().ExitCode.ShouldBe(CliApp.Failure));
        await _dashboard.Connection.Received(1).DisposeAsync();
    }

    [Fact]
    public async Task A_dashboard_that_refuses_is_a_warning_of_the_run()
    {
        _dashboard.Fail = _ => new LiveRefusedException("no.");
        _cli.Variables[DashboardReporter.ApiKeyVariable] = "key";

        (int exit, _, string error) = await RunLiveAsync();

        Assert.Multiple(
            () => exit.ShouldBe(0),
            () => error.ShouldContain("warning: the dashboard does not show this run live: no.\n", Case.Sensitive));
    }

    private Task<(int Exit, string Output, string Error)> RunLiveAsync() =>
        _cli.RunAsync("--project", "src/Shop/Shop.csproj", "--dashboard-live", "--dashboard-url", "https://d", "--dashboard-project", "p", "--dashboard-version", "v");

    [Fact]
    public async Task An_unknown_transport_is_a_usage_error()
    {
        (int exit, _, string error) = await _cli.RunAsync("--project", "src/Shop/Shop.csproj", "--dashboard-live-transport", "pigeon");

        Assert.Multiple(
            () => exit.ShouldBe(CliApp.UsageError),
            () => error.ShouldContain("Unknown live transport 'pigeon'. Use auto, websocket or http.", Case.Sensitive));
    }
}
