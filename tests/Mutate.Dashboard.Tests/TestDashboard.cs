using System.Collections.Concurrent;
using System.Net;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using MutateNet.Core;
using MutateNet.Testing;

namespace MutateNet.Dashboard.Tests;

/// <summary>A dashboard on an in-memory test server with its own database file.</summary>
internal sealed class TestDashboard : IAsyncDisposable
{
    public const string GlobalKey = "global-secret";
    public const string ProjectKey = "project-secret";
    public const string KeyedProject = "github.com/acme/keyed";

    private readonly string _directory;
    private readonly CallersContext _context;

    private TestDashboard(WebApplication app, string directory, ConcurrentQueue<string> logged, CallersContext context)
    {
        _context = context;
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

    public static Task<TestDashboard> StartAsync(bool withKeys = true, params (string Name, string Value)[] options) => StartAsync(withKeys, null, options);

    /// <summary>Starts it with other services than its own.</summary>
    public static async Task<TestDashboard> StartAsync(bool withKeys, Action<WebApplicationBuilder>? configure, params (string Name, string Value)[] options)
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
        var context = new CallersContext();
        builder.Services.AddSingleton<IReportStore>(new ContextStore(new SqliteReportStore(Path.Combine(directory, "dashboard.db")), context));
        configure?.Invoke(builder);
        WebApplication app = await DashboardApp.BuildAsync(builder);
        await app.StartAsync();
        return new TestDashboard(app, directory, logged, context);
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

    /// <summary>Sends a request with a key and reads the answer to an action.</summary>
    public async Task<ActionResult> ActAsync(HttpMethod method, string path, string? body = null, string key = GlobalKey)
    {
        using var request = new HttpRequestMessage(method, path) { Content = body is null ? null : new StringContent(body) };
        request.Headers.Add(DashboardApp.ApiKeyHeader, key);
        using HttpResponseMessage response = await Client.SendAsync(request);
        ActionResult result = System.Text.Json.JsonSerializer.Deserialize(await response.Content.ReadAsStringAsync(), PagesJsonContext.Default.ActionResult)!;
        Xunit.Assert.Equal((int)response.StatusCode, result.Status);
        return result;
    }

    /// <summary>Waits until nothing goes on with an added project, and returns it.</summary>
    public async Task<AddedProject> SettledAsync(string project)
    {
        IDashboardData data = App.Services.GetRequiredService<IDashboardData>();
        for (int i = 0; i < 600; i++)
        {
            if ((await data.ProjectAsync(project, null)).Added is { Activity: null } added && (added.CheckedAt ?? added.RunAt) is not null)
            {
                return added;
            }

            await Task.Delay(50);
        }

        throw new TimeoutException($"{project} is still busy.");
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

        // Nothing that waited for the store came back to the context it was called on.
        await _context.CheckAsync(() => Task.CompletedTask);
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
