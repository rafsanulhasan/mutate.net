using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using MutateNet.Core;

namespace MutateNet.Dashboard.Tests;

/// <summary>A dashboard on an in-memory test server with its own database file.</summary>
internal sealed class TestDashboard : IAsyncDisposable
{
    public const string GlobalKey = "global-secret";
    public const string ProjectKey = "project-secret";
    public const string KeyedProject = "github.com/acme/keyed";

    private readonly string _directory;

    private TestDashboard(WebApplication app, string directory)
    {
        App = app;
        _directory = directory;
        Client = app.GetTestClient();
    }

    public WebApplication App { get; }

    public HttpClient Client { get; }

    public static async Task<TestDashboard> StartAsync(bool withKeys = true)
    {
        string directory = Path.Combine(Path.GetTempPath(), "mutate-dashboard-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        WebApplicationBuilder builder = DashboardApp.CreateBuilder([]);
        builder.WebHost.UseTestServer();
        var settings = new Dictionary<string, string?>
        {
            ["Dashboard:Database"] = Path.Combine(directory, "dashboard.db"),
        };
        if (withKeys)
        {
            settings["Dashboard:ApiKeys:0"] = GlobalKey;
            settings["Dashboard:ProjectApiKeys:0:Project"] = KeyedProject;
            settings["Dashboard:ProjectApiKeys:0:Key"] = ApiKeyValidator.HashForConfig(ProjectKey);
        }

        builder.Configuration.AddInMemoryCollection(settings);
        WebApplication app = await DashboardApp.BuildAsync(builder);
        await app.StartAsync();
        return new TestDashboard(app, directory);
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        await App.StopAsync();
        await App.DisposeAsync();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try
        {
            Directory.Delete(_directory, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    /// <summary>A report with the given number of killed and survived mutants in one file.</summary>
    public static MutationReport Report(int killed, int survived, string projectPath = "/src/Calc/Calc.csproj")
    {
        var mutants = new List<Mutant>();
        for (int i = 0; i < killed + survived; i++)
        {
            mutants.Add(new Mutant
            {
                Id = i + 1,
                Key = new MutantKey((UInt128)(i + 1)),
                MutatorId = "arith.plus-to-minus",
                Description = "+ to -",
                FilePath = "Calc.cs",
                Location = new SourceLocation(3, 16, 3, 21, 40, 5),
                OriginalText = "a + b",
                ReplacementText = "a - b",
                Status = i < killed ? MutantStatus.Killed : MutantStatus.Survived,
                KillingTest = i < killed ? "CalcTests.Adds" : null,
            });
        }

        DateTimeOffset now = DateTimeOffset.UtcNow;
        return new MutationReport
        {
            ToolVersion = "1.0.0-test",
            StartedAt = now.AddSeconds(-5),
            EndedAt = now,
            Phases = [new ReportPhase("Calc:load", 12)],
            Projects = [new ReportProject("Calc", projectPath, "csharp", null, [], [new ReportFile("Calc.cs", mutants)])],
            Score = MutationScore.From(mutants),
        };
    }
}
