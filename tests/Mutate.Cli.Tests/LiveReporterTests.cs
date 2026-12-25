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

    private LiveReporter Reporter() =>
        new(new LiveRunStart("1", "app", "main", null, "1", DateTimeOffset.UnixEpoch), _dashboard, _warnings.Enqueue, TimeSpan.Zero);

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

        await reporter.EndAsync(3);

        Assert.Equal("1", Assert.IsType<LiveRunStart>(_dashboard.Sent.First()).Id);
        Assert.Equal(new LiveRunEnd("1", 3), _dashboard.Sent.Last());
        LiveRunUpdate[] updates = [.. _dashboard.Sent.OfType<LiveRunUpdate>()];
        Assert.Equal(Enumerable.Range(1, 250), updates.SelectMany(u => u.Results).Select(r => r.Id));
        Assert.All(updates, u => Assert.InRange(u.Results.Count, 0, LiveRun.MaxResults));
        Assert.Equal((250, 250, 200, 50, 301), (updates[^1].Done, updates[^1].ToTest, updates[^1].Counts.Killed, updates[^1].Counts.Survived, updates[^1].Phase.Length));
        Assert.True(_dashboard.Disposed);
        Assert.Empty(_warnings);
    }

    [Fact]
    public async Task The_next_projects_add_to_what_was_and_move_their_ids_up()
    {
        LiveReporter reporter = Reporter();
        reporter.Report(new SchedulerProgress(1, 2, Mutant(1, MutantStatus.Killed)));
        reporter.Report(new SchedulerProgress(2, 2, Mutant(2, MutantStatus.Killed)));
        reporter.NextPart(2);
        reporter.Report(new SchedulerProgress(1, 3, Mutant(1, MutantStatus.Survived)));

        await reporter.EndAsync(0);

        LiveRunUpdate[] updates = [.. _dashboard.Sent.OfType<LiveRunUpdate>()];
        Assert.Equal([1, 2, 3], updates.SelectMany(u => u.Results).Select(r => r.Id));
        Assert.Equal((3, 5), (updates[^1].Done, updates[^1].ToTest));
    }

    [Fact]
    public async Task After_a_lost_connection_it_begins_again_and_repeats_what_did_not_arrive()
    {
        _dashboard.Fail = n => n == 1 ? new IOException("gone") : null; // the first update
        LiveReporter reporter = Reporter();
        reporter.Report(new SchedulerProgress(1, 1, Mutant(1, MutantStatus.Killed)));
        await _dashboard.Failed.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        await reporter.EndAsync(0);

        Assert.Equal("the dashboard does not get live results, trying again every 5 seconds: gone", Assert.Single(_warnings));
        Assert.Equal(2, _dashboard.Sent.OfType<LiveRunStart>().Count());
        Assert.Equal(1, Assert.Single(_dashboard.Sent.OfType<LiveRunUpdate>().SelectMany(u => u.Results)).Id);
        Assert.IsType<LiveRunEnd>(_dashboard.Sent.Last());
    }

    [Fact]
    public async Task A_dashboard_that_refuses_is_left_alone()
    {
        _dashboard.Fail = _ => new LiveRefusedException("no.");
        LiveReporter reporter = Reporter();
        reporter.Phase("testing");
        await reporter.EndAsync(0);

        Assert.Equal("the dashboard does not show this run live: no.", Assert.Single(_warnings));
        Assert.Empty(_dashboard.Sent);
    }

    [Fact]
    public async Task A_dashboard_that_hangs_holds_the_run_up_for_seconds_only()
    {
        _dashboard.Hangs = true;
        LiveReporter reporter = Reporter();
        reporter.Phase("testing");
        await reporter.EndAsync(0).WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken);
        Assert.Empty(_dashboard.Sent);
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
            Assert.NotEqual(0, await stream.ReadAsync(new byte[4096], TestContext.Current.CancellationToken));
            await stream.WriteAsync(System.Text.Encoding.ASCII.GetBytes($"HTTP/1.1 {(int)answer} No\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"), TestContext.Current.CancellationToken);
            Exception failed = await Assert.ThrowsAnyAsync<Exception>(() => connecting);

            Assert.Equal(old ? "it has no live view: update it to preview8 or later." : null, (failed as LiveRefusedException)?.Message);
            Assert.Equal(old ? null : answer, (failed as HttpRequestException)?.StatusCode);
        }

        Assert.False(connection.IsConnected);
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

        Assert.Equal(0, exit);
        Assert.Equal(transport is null ? null : ("https://d", "key", transport), _dashboard.Connected);
        if (transport is null)
        {
            Assert.Equal("", error);
            return;
        }

        // Live also uploads the report at the end, which the page needs.
        Assert.StartsWith("warning: dashboard upload to https://d for p v failed", error, StringComparison.Ordinal);
        LiveRunStart start = Assert.IsType<LiveRunStart>(_dashboard.Sent.First());
        Assert.Equal(("p", "v", "m"), (start.Project, start.Version, start.Module));
        Assert.Equal(1, _dashboard.Sent.OfType<LiveRunUpdate>().Last().Counts.Killed);
        Assert.Equal(new LiveRunEnd(start.Id, 0), _dashboard.Sent.Last());
    }

    [Fact]
    public async Task Without_a_key_it_only_says_what_the_upload_misses()
    {
        (int exit, _, string error) = await _cli.RunAsync("--project", "src/Shop/Shop.csproj", "--dashboard-live", "--dashboard-url", "https://d", "--dashboard-project", "p", "--dashboard-version", "v");

        Assert.Equal(0, exit);
        Assert.Contains(DashboardReporter.ApiKeyVariable, Assert.Single(error.Split('\n', StringSplitOptions.RemoveEmptyEntries)), StringComparison.Ordinal);
        Assert.Null(_dashboard.Connected);
    }

    [Fact]
    public async Task A_run_that_breaks_down_still_ends_on_the_dashboard()
    {
        _cli.Module.Build = _ => throw new NotSupportedException("Something nobody thought of.");
        _cli.Variables[DashboardReporter.ApiKeyVariable] = "key";

        await Assert.ThrowsAsync<NotSupportedException>(RunLiveAsync);

        Assert.Equal(CliApp.Failure, Assert.IsType<LiveRunEnd>(_dashboard.Sent.Last()).ExitCode);
        Assert.True(_dashboard.Disposed);
    }

    [Fact]
    public async Task A_dashboard_that_refuses_is_a_warning_of_the_run()
    {
        _dashboard.Fail = _ => new LiveRefusedException("no.");
        _cli.Variables[DashboardReporter.ApiKeyVariable] = "key";

        (int exit, _, string error) = await RunLiveAsync();

        Assert.Equal(0, exit);
        Assert.Contains("warning: the dashboard does not show this run live: no.\n", error, StringComparison.Ordinal);
    }

    private Task<(int Exit, string Output, string Error)> RunLiveAsync() =>
        _cli.RunAsync("--project", "src/Shop/Shop.csproj", "--dashboard-live", "--dashboard-url", "https://d", "--dashboard-project", "p", "--dashboard-version", "v");

    [Fact]
    public async Task An_unknown_transport_is_a_usage_error()
    {
        (int exit, _, string error) = await _cli.RunAsync("--project", "src/Shop/Shop.csproj", "--dashboard-live-transport", "pigeon");

        Assert.Equal(CliApp.UsageError, exit);
        Assert.Contains("Unknown live transport 'pigeon'. Use auto, websocket or http.", error, StringComparison.Ordinal);
    }

    private sealed class FakeDashboard : ILiveConnection
    {
        private int _calls;

        public ConcurrentQueue<object> Sent { get; } = [];

        public (string, string, string)? Connected { get; private set; }

        /// <summary>The failure of a call, by its number from 0.</summary>
        public Func<int, Exception?> Fail { get; set; } = _ => null;

        public TaskCompletionSource Failed { get; } = new();

        public bool Hangs { get; set; }

        public bool Disposed { get; private set; }

        public bool IsConnected { get; private set; }

        public FakeDashboard Connect(string dashboard, string apiKey, LiveTransport transport)
        {
            Connected = (dashboard, apiKey, transport.ToString());
            return this;
        }

        public Task ConnectAsync(CancellationToken cancellationToken)
        {
            IsConnected = true;
            return Hangs ? Task.Delay(Timeout.Infinite, cancellationToken) : Task.CompletedTask;
        }

        public Task SendAsync(string method, object message, CancellationToken cancellationToken)
        {
            if (Fail(_calls++) is { } failure)
            {
                IsConnected = false;
                Failed.TrySetResult();
                throw failure;
            }

            Assert.Equal(message switch { LiveRunStart => LiveRun.Start, LiveRunUpdate => LiveRun.Update, _ => LiveRun.End }, method);
            Sent.Enqueue(message);
            return Task.CompletedTask;
        }

        public ValueTask DisposeAsync()
        {
            Disposed = true;
            return ValueTask.CompletedTask;
        }
    }

    private sealed class NoNetwork : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => throw new HttpRequestException("no network");
    }
}
