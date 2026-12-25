using MutateNet.Core;
using MutateNet.Mtp;
using static MutateNet.Cli.Tests.Fakes;

namespace MutateNet.Cli.Tests;

/// <summary>Which target frameworks a run tests, and one report over several of them.</summary>
public sealed class FrameworkRunTests : IDisposable
{
    private readonly CliSandbox _cli = new();

    public FrameworkRunTests()
    {
        _cli.WriteShop();
        _cli.Host = _cli.Host with
        {
            TestFrameworks = (_, _, _) => Task.FromResult(new TestProjectFrameworks(["net9.0", "net10.0", "net11.0", "net11.0-android"], ["net11.0", "net10.0", "net9.0"], ["net11.0", "net10.0"])),
        };
    }

    public void Dispose() => _cli.Dispose();

    private Task<(int Exit, string Output, string Error)> RunAsync(params string[] args) =>
        _cli.RunAsync(["--project", "src/Shop/Shop.csproj", "--concurrency", "1", "--reporter", "json", .. args]);

    [Theory]
    [InlineData(new[] { "--framework", "net10.0" }, new[] { "net10.0" })]
    [InlineData(new[] { "--framework", "NET10.0", "--framework", "net9.0" }, new[] { "net10.0", "net9.0" })]
    // All of them that a runtime is there for.
    [InlineData(new[] { "--framework", "all" }, new[] { "net11.0", "net10.0" })]
    public async Task Tests_are_built_for_each_framework_asked_for(string[] asked, string[] expected)
    {
        (int exit, string output, string error) = await RunAsync(asked);

        Assert.True(exit == CliApp.Success, output + error);
        Assert.Equal(expected, _cli.BuiltTests.Select(b => b.Properties["TargetFramework"]).Distinct());
    }

    [Theory]
    [InlineData("net8.0", "--framework net8.0: no test project targets it (Shop.Tests targets net9.0, net10.0, net11.0, net11.0-android).")]
    [InlineData("net11.0-android", "--framework net11.0-android: its tests do not run as a program on this machine (docs/platforms.md).")]
    public async Task A_framework_that_can_not_be_had_is_an_error(string framework, string expected)
    {
        (int exit, _, string error) = await RunAsync("--framework", framework);

        Assert.Equal((CliApp.UsageError, expected), (exit, error.Trim()));
        Assert.Empty(_cli.BuiltTests);
    }

    [Fact]
    public async Task A_test_project_without_the_framework_runs_for_its_own()
    {
        _cli.WriteTestProject("Old.Tests", "Shop");
        CliHost host = _cli.Host;
        _cli.Host = host with
        {
            TestFrameworks = (project, properties, token) => project.Contains("Old.Tests", StringComparison.Ordinal)
                ? Task.FromResult(new TestProjectFrameworks(["net9.0"], ["net9.0"], []))
                : host.TestFrameworks(project, properties, token),
        };

        (_, string output, _) = await RunAsync("--framework", "net10.0", "-t", "tests/*");

        Assert.Multiple(
            () => output.ShouldContain("Old.Tests has none of the frameworks asked for (net10.0); it runs for its own, net9.0.\n", Case.Sensitive),
            () => _cli.BuiltTests.Select(b => (Path.GetFileNameWithoutExtension(b.Project), b.Properties.GetValueOrDefault("TargetFramework"))).Order().ShouldBe([("Old.Tests", null), ("Shop.Tests", "net10.0")]));
    }

    [Theory]
    [InlineData("<Project><PropertyGroup><AssemblyName>Bank</AssemblyName></PropertyGroup></Project>", "Bank.dll", 2)]
    [InlineData("<Project />", "Shop.dll", 2)]
    // Another assembly than the project's.
    [InlineData("<Project />", "Bank.dll", 1)]
    // A file that can't be read goes by its name.
    [InlineData("<Project>", "Shop.dll", 2)]
    public void Tests_are_grouped_by_the_build_of_the_project_they_load(string project, string assembly, int groups)
    {
        string[] applications = [_cli.PathOf("a", "Tests.dll"), _cli.PathOf("b", "Tests.dll")];
        foreach ((string folder, Type type) in new[] { ("a", typeof(CliApp)), ("b", typeof(Assert)) })
        {
            Directory.CreateDirectory(_cli.PathOf(folder));
            File.Copy(type.Assembly.Location, _cli.PathOf(folder, assembly));
        }

        FrameworkRun.ByFramework(applications, a => a, _cli.Write("src/Shop/Shop.csproj", project)).Count.ShouldBe(groups);
    }

    [Fact]
    public async Task Tests_that_load_different_builds_of_the_project_get_mutants_for_each()
    {
        _cli.Module.Build = request => Result(request, "csharp", Mutant(request.FirstMutantId));
        CliHost host = _cli.Host;
        _cli.Host = host with
        {
            BuildTests = async (project, properties, token, log) =>
            {
                await host.BuildTests(project, properties, token, log);
                string framework = properties["TargetFramework"];
                string folder = Directory.CreateDirectory(_cli.PathOf("tests", "Shop.Tests", "bin", framework)).FullName;
                File.Copy((framework == "net11.0" ? typeof(CliApp) : typeof(Assert)).Assembly.Location, Path.Combine(folder, "Shop.dll"), overwrite: true);
                return Path.Combine(folder, "Shop.Tests.dll");
            },
        };

        (int exit, string output, string error) = await RunAsync("--framework", "all");

        Assert.Multiple(
            () => (exit, error).ShouldBe((CliApp.Success, "")),
            () => _cli.Module.Requests.Count.ShouldBe(2),
            () => output.ShouldContain("Shop", Case.Sensitive));
    }

    [Fact]
    public async Task Test_projects_of_different_frameworks_do_the_same_without_being_asked()
    {
        _cli.Module.Build = request => Result(request, "csharp", Mutant(request.FirstMutantId));
        _cli.WriteTestProject("Old.Tests", "Shop");
        _cli.Host = _cli.Host with
        {
            BuildSolution = (_, _, _, _) => Task.FromResult((0, "")),
            BuiltTargetPath = (project, _, _) => Task.FromResult<string?>(CliSandbox.ApplicationOf(project)),
        };
        File.Copy(typeof(CliApp).Assembly.Location, _cli.PathOf("tests", "Shop.Tests", "bin", "Shop.dll"));
        File.Copy(typeof(Assert).Assembly.Location, _cli.PathOf("tests", "Old.Tests", "bin", "Shop.dll"));

        (int exit, string output, string error) = await RunAsync();

        Assert.Multiple(
            () => (exit == CliApp.Success).ShouldBeTrue(output + error),
            () => _cli.Module.Requests.Count.ShouldBe(2));
    }

    [Fact]
    public async Task The_run_settings_of_a_project_are_looked_up_for_each_framework()
    {
        var asked = new System.Collections.Concurrent.ConcurrentBag<string>();
        _cli.Host = _cli.Host with
        {
            ProjectRunSettings = (_, properties, _) =>
            {
                asked.Add(properties["TargetFramework"]);
                return Task.FromResult(ProjectRunSettings.None);
            },
        };

        (int exit, string output, string error) = await RunAsync("--framework", "all");

        Assert.True(exit == CliApp.Success, output + error);
        Assert.Equal(["net10.0", "net11.0"], asked.Order());
    }

    [Fact]
    public void The_command_line_wins_over_the_settings()
    {
        var config = new MutateConfig { TargetFrameworks = ["net9.0"] };

        Assert.Equal(["net9.0"], FrameworkRun.Asked(CommandLine.Parse(["run"]), config));
        Assert.Equal(["net10.0", "net11.0"], FrameworkRun.Asked(CommandLine.Parse(["run", "--framework", "net10.0;net11.0"]), config));
    }

    [Theory]
    [InlineData(MutantStatus.Survived, MutantStatus.Killed, MutantStatus.Killed, "net11.0: Survived; net10.0: Killed")]
    [InlineData(MutantStatus.NoCoverage, MutantStatus.Survived, MutantStatus.Survived, "net11.0: NoCoverage; net10.0: Survived")]
    [InlineData(MutantStatus.HitLimit, MutantStatus.NoCoverage, MutantStatus.HitLimit, "net11.0: HitLimit; net10.0: NoCoverage")]
    [InlineData(MutantStatus.HitLimit, MutantStatus.Timeout, MutantStatus.HitLimit, "net11.0: HitLimit; net10.0: Timeout")]
    [InlineData(MutantStatus.NoCoverage, MutantStatus.Pending, MutantStatus.NoCoverage, "net11.0: NoCoverage; net10.0: Pending")]
    [InlineData(MutantStatus.CompileError, MutantStatus.Pending, MutantStatus.Pending, "net11.0: CompileError; net10.0: Pending")]
    [InlineData(MutantStatus.Killed, MutantStatus.Killed, MutantStatus.Killed, null)]
    public void The_same_mutant_in_two_frameworks_counts_once(MutantStatus first, MutantStatus second, MutantStatus expected, string? reason)
    {
        Mutant a = Mutant(1, first);
        Mutant b = a.WithId(2);
        b.Status = second;
        (a.TargetFramework, b.TargetFramework) = ("net11.0", "net10.0");

        Mutant merged = FrameworkRun.Merge([[a], [b]]).ShouldHaveSingleItem();

        (merged.Status, merged.StatusReason).ShouldBe((expected, reason));
    }
}

/// <summary>End to end on tests/fixtures/Frameworks: a C# and an F# library, and their tests, for .NET 10 and .NET 11.</summary>
public sealed class FrameworksSampleTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("mutate-frameworks-").FullName;

    public void Dispose() => TestSandbox.TryDeleteDirectory(_root);

    [Fact]
    public async Task One_report_covers_the_code_of_every_framework()
    {
        SolutionSample.CopySample(_root, "Frameworks");
        string sample = Path.Combine(_root, "Frameworks");
        string folder = Path.Combine(_root, "out");
        using var output = new StringWriter();
        using var error = new StringWriter();

        int exit = await CliApp.RunAsync(
            ["run", "--project", Path.Combine(sample, "Clock"), "--project", Path.Combine(sample, "ClockFSharp"), "--test-project", Path.Combine(sample, "Clock.Tests"), "--framework", "all", "--output", folder, "--concurrency", "2", "--reporter", "json"],
            "mutate", output, error, TestContext.Current.CancellationToken);

        Assert.True(exit == CliApp.Success, output + error.ToString());
        Assert.Contains("  Clock: mutated for net11.0, net10.0\n", (output + error.ToString()).ReplaceLineEndings("\n"), StringComparison.Ordinal);
        await using FileStream stream = File.OpenRead(Path.Combine(folder, "mutate-report.json"));
        MutationReport report = (await MutationReport.ReadAsync(stream, TestContext.Current.CancellationToken))!;
        Assert.Equal(["Clock", "ClockFSharp"], report.Projects.Select(p => p.Name));
        Mutant[] clock = [.. report.Projects[0].Files.SelectMany(f => f.Mutants)];
        Assert.Equal(["10 + 1", "5 * 2", "hour + by", "hour - by"], clock.Select(m => m.OriginalText).Order(StringComparer.Ordinal));
        Assert.All(report.Projects.SelectMany(p => p.Files).SelectMany(f => f.Mutants), m => Assert.Equal(MutantStatus.Killed, m.Status));
        Assert.Equal("net11.0: Killed; net10.0: Survived", clock.Single(m => m.OriginalText == "hour - by").StatusReason);
        Assert.Contains(report.Projects[1].Files.SelectMany(f => f.Mutants), m => m.OriginalText == "5 * 2");
    }
}
