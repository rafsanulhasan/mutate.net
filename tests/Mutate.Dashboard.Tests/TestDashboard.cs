using System.Collections.Concurrent;
using System.Net;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using MutateNet.Core;

namespace MutateNet.Dashboard.Tests;

/// <summary>A dashboard on an in-memory test server with its own database file.</summary>
internal sealed class TestDashboard : IAsyncDisposable
{
    public const string GlobalKey = "global-secret";
    public const string ProjectKey = "project-secret";
    public const string KeyedProject = "github.com/acme/keyed";

    private readonly string _directory;

    private TestDashboard(WebApplication app, string directory, ConcurrentQueue<string> logged)
    {
        Logged = logged;
        App = app;
        _directory = directory;
        Client = app.GetTestClient();
    }

    public WebApplication App { get; }

    public HttpClient Client { get; }

    /// <summary>What the dashboard logged under its own names, as "Level: message".</summary>
    public ConcurrentQueue<string> Logged { get; }

    /// <summary>The database file, to look into or fill directly.</summary>
    public string Database => Path.Combine(_directory, "dashboard.db");

    public static async Task<TestDashboard> StartAsync(bool withKeys = true, params (string Name, string Value)[] options)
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

        foreach ((string name, string value) in options)
        {
            settings[name] = value;
        }

        builder.Configuration.AddInMemoryCollection(settings);
        var logged = new ConcurrentQueue<string>();
        builder.Logging.ClearProviders().AddProvider(new Recorder(logged));
        WebApplication app = await DashboardApp.BuildAsync(builder);
        await app.StartAsync();
        return new TestDashboard(app, directory, logged);
    }

    /// <summary>Uploads a report with the global key and returns its JSON as sent.</summary>
    public async Task<string> UploadAsync(string path, MutationReport report, IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>? sources = null)
    {
        byte[] body = ReportUploadDocument.ToUtf8Bytes(report, sources);
        using var request = new HttpRequestMessage(HttpMethod.Put, "/api/reports/" + path) { Content = new ByteArrayContent(body) };
        request.Headers.Add(DashboardApp.ApiKeyHeader, GlobalKey);
        using HttpResponseMessage response = await Client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        return Encoding.UTF8.GetString(body);
    }

    /// <summary>The status and the text of an answer.</summary>
    public async Task<(HttpStatusCode Status, string Text)> GetAsync(string path)
    {
        using HttpResponseMessage response = await Client.GetAsync(path);
        return (response.StatusCode, await response.Content.ReadAsStringAsync());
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

    private sealed class Recorder(ConcurrentQueue<string> logged) : ILoggerProvider, ILogger
    {
        public ILogger CreateLogger(string categoryName) =>
            categoryName.StartsWith("Microsoft", StringComparison.Ordinal) ? Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance : this;

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            logged.Enqueue($"{logLevel}: {formatter(state, exception)}");

        public void Dispose()
        {
        }
    }
}
