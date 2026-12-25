using System.Net;
using System.Text;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using MutateNet.Core;
using MutateNet.Testing;

namespace MutateNet.Dashboard.Tests;

/// <summary>Nothing goes back to the context of its caller. <see cref="TestDashboard"/> checks what waits for the store.</summary>
public sealed class CallersContextTests : IDisposable
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 25, 0, 0, 0, TimeSpan.Zero);

    private readonly CallersContext _context = new();
    private readonly string _folder = Directory.CreateTempSubdirectory("mutate-context-").FullName;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public async Task Git()
    {
        using var git = new FakeCommand(new FakeAnswer { Output = "ref: refs/heads/main\tHEAD\n" + new string('a', 40) + "\tHEAD\n" });

        Checkout found = await _context.CheckAsync(() => new GitClient([], git.FilePath).UpdateAsync("https://host/a", "", _folder, Token));

        Assert.Equal("main", found.Version);
    }

    [Fact]
    public async Task A_run()
    {
        using var mutate = new FakeCommand(new FakeAnswer { Output = "tested" });
        await using TestDashboard dashboard = await TestDashboard.StartAsync(true, ("Dashboard:Runs:Command", mutate.FilePath), ("Dashboard:Runs:Enabled", "true"));
        var source = new ProjectSource("app", ProjectKind.Folder, _folder, "", "", "", s_now);

        RunOutcome outcome = await _context.CheckAsync(() =>
            dashboard.App.Services.GetRequiredService<MutationRunner>().RunAsync(source, "main", _folder, Path.Combine(_folder, "out"), Token));

        Assert.Equal(("The run wrote no report.", "tested"), (outcome.Error, outcome.Log));
    }

    [Fact]
    public async Task Reports_in_a_folder()
    {
        await File.WriteAllBytesAsync(Path.Combine(_folder, ReportImporter.FileName), ReportUploadDocument.ToUtf8Bytes(TestDashboard.Report(1, 1), null), Token);
        await using TestDashboard dashboard = await TestDashboard.StartAsync();

        Assert.Equal((1, null), await _context.CheckAsync(() =>
            dashboard.App.Services.GetRequiredService<ReportImporter>().ImportAllAsync("app", "main", _folder, _folder, Token)));
    }

    [Fact]
    public async Task The_health_check() =>
        Assert.Equal(1, await _context.CheckAsync(() => new DashboardProgram(TextWriter.Null, TextWriter.Null, false, (_, _) => { }).RunAsync(["--health-check"], "1")));

    [Fact]
    public async Task The_pages_data_on_the_server()
    {
        await using TestDashboard dashboard = await TestDashboard.StartAsync();
        await dashboard.UploadAsync("app/main", TestDashboard.Report(1, 1));
        ServerDashboardData data = dashboard.App.Services.GetRequiredService<ServerDashboardData>();

        Assert.Single((await _context.CheckAsync(data.HomeAsync)).Projects);
        Assert.Equal("main", (await _context.CheckAsync(() => data.ProjectAsync("app", null))).Selected);
        Assert.Equal(50, (await _context.CheckAsync(() => data.ReportAsync("app", "main", null)))!.Score);
    }

    [Fact]
    public async Task News_from_the_hub()
    {
        await using var dashboard = new ListeningDashboard();
        await dashboard.StartAsync();
        var feed = new HubLiveFeed(new Browser(_context, null, dashboard.Address + "/"));

        IAsyncDisposable watch = await _context.CheckAsync(() => feed.WatchAsync(null, _ => Task.CompletedTask, () => Task.CompletedTask));

        await _context.CheckAsync(() => watch.DisposeAsync().AsTask());
    }

    [Fact]
    public async Task A_run_that_lost_its_connection()
    {
        var runs = new LiveRuns(new Clock(_context));
        runs.Start(new LiveRunStart("1", "app", "main", null, "1.0.0", s_now), "a");

        await _context.CheckAsync(() => runs.DisconnectedAsync("a"));

        Assert.Equal(LiveState.Lost, runs.Get("1")!.View.State);
    }

    [Fact]
    public async Task News_on_the_server()
    {
        var runs = new LiveRuns(TimeProvider.System);
        var news = new TaskCompletionSource();
        int count = 0;
        await using (await new ServerLiveFeed(runs).WatchAsync(null, News, () => Task.CompletedTask))
        {
            runs.Start(new LiveRunStart("1", "app", "main", null, "1.0.0", s_now), "a");
            runs.Start(new LiveRunStart("2", "app", "main", null, "1.0.0", s_now), "a");
            // The second comes when the first has been dealt with.
            await news.Task.WaitAsync(TimeSpan.FromSeconds(20), Token);
        }

        await _context.CheckAsync(() => Task.CompletedTask);

        Task News(LiveRunNews _)
        {
            if (++count == 2)
            {
                news.SetResult();
            }

            return _context.Later();
        }
    }

    [Fact]
    public async Task The_pages_data_over_http()
    {
        using var http = new HttpClient(new Answers(_context, "null")) { BaseAddress = new Uri("https://host/") };
        var data = new HttpDashboardData(http);

        await _context.CheckAsync(data.HomeAsync);
        await _context.CheckAsync(() => data.ProjectAsync("app", null));
        await _context.CheckAsync(data.LiveRunsAsync);
        await _context.CheckAsync(() => data.LiveRunAsync("1"));
        await _context.CheckAsync(() => data.ActAsync("key", "app", ProjectAction.Check));
    }

    [Fact]
    public async Task Leaving_for_the_sign_in_page()
    {
        using var leaving = new CancellationTokenSource();
        using var http = new HttpMessageInvoker(new SignInHandler(new Browser(_context, leaving)) { InnerHandler = new Answers(_context, null) });
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://host/api/live");

        await _context.ThrowsAsync<OperationCanceledException>(() => http.SendAsync(request, leaving.Token));
    }

    /// <summary>A clock whose timers are due soon.</summary>
    private sealed class Clock(CallersContext context) : TimeProvider
    {
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            ITimer timer = System.CreateTimer(callback, state, TimeSpan.FromMilliseconds(50), period);
            context.Enter();
            return timer;
        }
    }

    /// <summary>Answers with a text, or that a sign-in is needed, after a moment.</summary>
    private sealed class Answers(CallersContext context, string? text) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var response = new HttpResponseMessage(text is null ? HttpStatusCode.Unauthorized : HttpStatusCode.OK) { Content = new StringContent(text ?? "", Encoding.UTF8, "application/json") };
            if (text is null)
            {
                response.Headers.WwwAuthenticate.Add(new(SignInHandler.Challenge));
            }

            return context.Later(response);
        }
    }

    /// <summary>A browser that has left the page a moment after it is told to.</summary>
    private sealed class Browser : NavigationManager
    {
        private readonly CallersContext _context;
        private readonly CancellationTokenSource? _leaving;

        public Browser(CallersContext context, CancellationTokenSource? leaving, string root = "https://host/")
        {
            (_context, _leaving) = (context, leaving);
            Initialize(root, root + "live");
        }

        protected override void NavigateToCore(string uri, NavigationOptions options)
        {
            _leaving!.CancelAfter(50);
            _context.Enter();
        }
    }
}
