using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http.Features;
using MutateNet.Testing;
using NSubstitute;
using Shouldly;

namespace MutateNet.Dashboard.Tests;

/// <summary>How the dashboard starts mutate.net for a project.</summary>
public sealed class MutationRunnerTests : IDisposable
{
    private static readonly ProjectSource s_source = new("app", ProjectKind.Folder, "/none", "", "", "", new(2026, 12, 25, 0, 0, 0, TimeSpan.Zero));

    private readonly string _folder = Directory.CreateTempSubdirectory("mutate-runner-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private static MutationRunner Runner(DashboardOptions options, params string[] addresses)
    {
        IServer server = Substitute.For<IServer>();
        IServerAddressesFeature listening = Substitute.For<IServerAddressesFeature>();
        listening.Addresses.Returns(addresses);
        var features = new FeatureCollection();
        features.Set(listening);
        server.Features.Returns(features);
        return new MutationRunner(options, new ApiKeyValidator(options), server);
    }

    private Task<RunOutcome> RunAsync(DashboardOptions options, params string[] addresses) =>
        Runner(options with { RunsEnabled = true }, addresses).RunAsync(s_source, "main", _folder, Path.Combine(_folder, "out"), TestContext.Current.CancellationToken);

    [Fact]
    public async Task A_run_that_takes_too_long_is_stopped()
    {
        using var mutate = new FakeCommand(new FakeAnswer { DelayMilliseconds = 60_000 });

        RunOutcome outcome = await RunAsync(new DashboardOptions { RunCommand = mutate.FilePath, RunTimeout = TimeSpan.FromSeconds(0.6) });

        (outcome.Report, outcome.Error).ShouldBe((null, "The run was stopped after 0 minutes (Runs:TimeoutMinutes)."));
    }

    [Fact]
    public async Task The_report_of_the_run_before_is_not_taken_for_this_one()
    {
        using var mutate = new FakeCommand(
            new FakeAnswer { Times = 1, FolderArgument = "--output", FileName = ReportImporter.FileName, FileText = "{}" },
            new FakeAnswer());
        var options = new DashboardOptions { RunCommand = mutate.FilePath };

        RunOutcome first = await RunAsync(options), second = await RunAsync(options);

        Assert.Multiple(
            () => (first.Report, first.Error).ShouldBe((Path.Combine(_folder, "out", ReportImporter.FileName), null)),
            () => (second.Report, second.Error).ShouldBe((null, "The run wrote no report.")));
    }

    [Fact]
    public void The_program_of_the_settings_may_have_arguments_of_its_own()
    {
        Assert.Multiple(
            () => Commands("dotnet \"my mutate.dll\"").ShouldBe(["dotnet|my mutate.dll"]),
            // Not a line of arguments, so it is a name.
            () => Commands("odd\"name").ShouldBe(["odd\"name"]),
            () => Commands("").ShouldBe(["dotnet-mutate", "mutate", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".dotnet", "tools", "dotnet-mutate")]));

        static IEnumerable<string> Commands(string command) => Runner(new DashboardOptions { RunCommand = command }).Commands().Select(c => string.Join('|', c));
    }

    [Fact]
    public async Task The_projects_code_sees_nothing_of_the_dashboards_settings()
    {
        string[] hidden = ["Dashboard__TestOnly", "DASHBOARD:TestOnly", "aspnetcore_TESTONLY"], seen = ["TestOnly_Dashboard__", "TestOnly_Dashboard:", "TestOnly_ASPNETCORE_", "TestOnlySocket"];
        foreach (string name in hidden.Concat(seen))
        {
            Environment.SetEnvironmentVariable(name, "x");
        }

        try
        {
            using var mutate = new FakeCommand(new FakeAnswer());

            await RunAsync(new DashboardOptions { RunCommand = mutate.FilePath });

            Dictionary<string, string> variables = mutate.Calls.ShouldHaveSingleItem().Variables;
            Assert.Multiple(
                () => variables.Keys.Where(hidden.Contains).ShouldBeEmpty(),
                () => variables.Keys.Where(seen.Contains).ShouldBe(seen, ignoreOrder: true),
                // It listens nowhere, so nothing can be sent to it.
                () => variables.Keys.ShouldNotContain("MUTATE_DASHBOARD_LIVE"));
        }
        finally
        {
            foreach (string name in hidden.Concat(seen))
            {
                Environment.SetEnvironmentVariable(name, null);
            }
        }
    }

    [Theory]
    [InlineData("http://localhost:3", "https://[::]:2", "http://[::]:3")]
    [InlineData("http://localhost:1", "http://0.0.0.0:1")]
    [InlineData("http://localhost:1", "http://*:1")]
    [InlineData("http://localhost:1", "http://+:1")]
    [InlineData("http://localhost:3", "https://a:2", "http://[::]:3")]
    [InlineData("https://a:2", "https://a:2")]
    public async Task A_run_sends_its_results_to_the_dashboard(string address, params string[] listening)
    {
        using var mutate = new FakeCommand(new FakeAnswer());

        await RunAsync(new DashboardOptions { RunCommand = mutate.FilePath }, listening);

        Dictionary<string, string> variables = mutate.Calls.ShouldHaveSingleItem().Variables;
        Assert.Multiple(
            () => variables["MUTATE_DASHBOARD_URL"].ShouldBe(address),
            () => variables["MUTATE_DASHBOARD_API_KEY"].Length.ShouldBe(48),
            () => variables["MUTATE_DASHBOARD_LIVE"].ShouldBe("1"));
    }
}
