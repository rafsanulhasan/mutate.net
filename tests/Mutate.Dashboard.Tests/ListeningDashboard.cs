using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using MutateNet.Testing;

namespace MutateNet.Dashboard.Tests;

/// <summary>A dashboard that listens on a free port of this machine and may run a fake mutate.net.</summary>
internal sealed class ListeningDashboard(params FakeAnswer[] answers) : IAsyncDisposable
{
    public const string Key = "global-secret";

    private WebApplication _app = null!;

    /// <summary>Its address, such as http://127.0.0.1:41234.</summary>
    public string Address => _app.Urls.Single();

    public IServiceProvider Services => _app.Services;

    /// <summary>A folder of its own, with its database in <c>data</c>.</summary>
    public string Folder { get; } = Directory.CreateTempSubdirectory("mutate-listening-").FullName;

    /// <summary>What it starts to run mutation tests.</summary>
    public FakeCommand Mutate { get; } = new(answers);

    /// <summary>More settings, for the next start.</summary>
    public Dictionary<string, string?> Settings { get; } = [];

    public ValueTask StartAsync() => StartAsync("http://127.0.0.1:0", null);

    /// <summary>Stops it and starts it again at its address.</summary>
    /// <param name="beforeStart">Prepares the new one before it listens.</param>
    public async ValueTask RestartAsync(Action<IServiceProvider>? beforeStart = null)
    {
        string address = Address;
        await _app.StopAsync();
        await _app.DisposeAsync();
        await StartAsync(address, beforeStart);
    }

    private async ValueTask StartAsync(string address, Action<IServiceProvider>? beforeStart)
    {
        WebApplicationBuilder builder = DashboardApp.CreateBuilder(["--urls", address]);
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Dashboard:Database"] = Path.Combine(Folder, "data", "dashboard.db"),
            ["Dashboard:ApiKeys:0"] = Key,
            ["Dashboard:Runs:Enabled"] = "true",
            ["Dashboard:Runs:Command"] = Mutate.FilePath,
        });
        builder.Configuration.AddInMemoryCollection(Settings);
        builder.Logging.ClearProviders();
        _app = await DashboardApp.BuildAsync(builder);
        beforeStart?.Invoke(_app.Services);
        await _app.StartAsync();
    }

    public async ValueTask DisposeAsync()
    {
        await _app.StopAsync();
        await _app.DisposeAsync();
        Mutate.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        ProjectWorker.DeleteFolder(Folder);
    }
}
