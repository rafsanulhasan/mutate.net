using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using MutateNet.Cli;
using MutateNet.Core;
using MutateNet.Testing;

namespace MutateNet.Dashboard.Tests;

/// <summary>A dashboard that listens on a port, which WebSockets and the programs it starts need.</summary>
public sealed class ListeningTests : IAsyncLifetime
{
    private readonly string _folder = Directory.CreateTempSubdirectory("mutate-listening-").FullName;
    private readonly FakeCommand _mutate = new(new FakeAnswer { ExitCode = 1 });
    private WebApplication _app = null!;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private string Address => _app.Urls.Single();

    public async ValueTask InitializeAsync()
    {
        WebApplicationBuilder builder = DashboardApp.CreateBuilder(["--urls", "http://127.0.0.1:0"]);
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Dashboard:Database"] = Path.Combine(_folder, "data", "dashboard.db"),
            ["Dashboard:ApiKeys:0"] = TestDashboard.GlobalKey,
            ["Dashboard:Runs:Enabled"] = "true",
            ["Dashboard:Runs:Command"] = _mutate.FilePath,
        });
        builder.Logging.ClearProviders();
        _app = await DashboardApp.BuildAsync(builder);
        await _app.StartAsync(Token);
    }

    public async ValueTask DisposeAsync()
    {
        await _app.StopAsync(CancellationToken.None);
        await _app.DisposeAsync();
        _mutate.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        ProjectWorker.DeleteFolder(_folder);
    }

    [Theory]
    [InlineData("Auto")]
    [InlineData("WebSocket")]
    [InlineData("Http")]
    public async Task The_tool_sends_a_run_over_each_transport(string transport)
    {
        LiveRuns runs = _app.Services.GetRequiredService<LiveRuns>();
        Mutant[] mutants = [.. TestDashboard.Report(150, 1).Projects[0].Files[0].Mutants];
        var warnings = new List<string>();
        var reporter = new LiveReporter(
            new LiveRunStart("1", "app", "main", "core", "1", DateTimeOffset.UtcNow),
            new SignalRLiveConnection(Address, TestDashboard.GlobalKey, Enum.Parse<LiveTransport>(transport)), warnings.Add, TimeSpan.FromMilliseconds(10));

        reporter.Phase("testing");
        reporter.Mutants(mutants);
        for (int i = 0; i < mutants.Length; i++)
        {
            reporter.Report(new SchedulerProgress(i + 1, mutants.Length, mutants[i]));
        }

        await reporter.EndAsync(3);

        Assert.Empty(warnings);
        LiveRunDetails run = runs.Get("1")!;
        Assert.Equal((LiveState.Ended, 3, "testing", 151, 151), (run.View.State, run.View.ExitCode, run.View.Phase, run.View.Done, run.View.ToTest));
        Assert.Equal((150, 1, 0), (run.View.Counts.Killed, run.View.Counts.Survived, run.View.Counts.Pending));
        Assert.Equal(mutants.Select(m => m.Id), run.Results.Select(r => r.Id));
    }

    [Theory]
    [InlineData("wrong", "missing or invalid upload key for app.")]
    [InlineData("", "missing or invalid upload key for app.")]
    public async Task A_refused_run_says_why_once(string key, string reason)
    {
        var warnings = new List<string>();
        await using var reporter = new LiveReporter(new LiveRunStart("1", "app", "main", null, "1", DateTimeOffset.UtcNow), new SignalRLiveConnection(Address, key, LiveTransport.Auto), warnings.Add, TimeSpan.Zero);
        reporter.Phase("testing");
        await reporter.EndAsync(0);

        Assert.Equal("the dashboard does not show this run live: " + reason, Assert.Single(warnings));
    }

    [Fact]
    public async Task Its_own_runs_get_an_address_and_a_key_for_their_project_only()
    {
        // What the dashboard's settings may look like in its own environment.
        const string setting = "Dashboard__ApiKeys__7";
        Environment.SetEnvironmentVariable(setting, "secret");
        try
        {
            MutationRunner runner = _app.Services.GetRequiredService<MutationRunner>();
            await runner.RunAsync(new ProjectSource("app", ProjectKind.Folder, _folder, "", "", "", DateTimeOffset.UtcNow), "main", _folder, Path.Combine(_folder, "out"), Token);
        }
        finally
        {
            Environment.SetEnvironmentVariable(setting, null);
        }

        Dictionary<string, string> variables = Assert.Single(_mutate.Calls).Variables;
        Assert.Equal((Address, "1"), (variables["MUTATE_DASHBOARD_URL"], variables["MUTATE_DASHBOARD_LIVE"]));
        Assert.DoesNotContain(setting, variables.Keys);
        Assert.NotEqual(TestDashboard.GlobalKey, variables["MUTATE_DASHBOARD_API_KEY"]);
        Assert.False(_app.Services.GetRequiredService<ApiKeyValidator>().IsValid("app", variables["MUTATE_DASHBOARD_API_KEY"]));
    }
}
