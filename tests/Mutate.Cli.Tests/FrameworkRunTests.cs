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

    private readonly StringWriter _said = new();

    /// <summary>Test projects with other frameworks each, of which the second takes longer to look up.</summary>
    private Task<(IReadOnlyList<TestBuild>? Builds, string? Error)> PlanAsync(params string[] asked)
    {
        CliHost host = _cli.Host with
        {
            TestFrameworks = async (project, _, token) =>
            {
                if (project == "b/B.csproj")
                {
                    await Task.Delay(100, token);
                    return new TestProjectFrameworks(["net9.0", "net11.0-ios"], ["net9.0"], []);
                }

                return new TestProjectFrameworks(["net10.0"], ["net10.0"], ["net10.0"]);
            },
        };
        return FrameworkRun.PlanAsync(["a/A.csproj", "b/B.csproj"], asked, new Dictionary<string, string>(), host, new StepReporter(_said, false, host.Time), TestContext.Current.CancellationToken);
    }

    [Theory]
    [InlineData("net10.0", "A (net10.0), B")]
    [InlineData("net9.0", "A, B (net9.0)")]
    [InlineData("net9.0 net10.0", "A (net10.0), B (net9.0)")]
    [InlineData("all", "A (net10.0), B")]
    [InlineData("net10.0 net8.0", "--framework net8.0: no test project targets it (A targets net10.0; B targets net9.0, net11.0-ios).")]
    [InlineData("net11.0-ios", "--framework net11.0-ios: its tests do not run as a program on this machine (docs/platforms.md).")]
    public async Task Each_test_project_runs_for_the_frameworks_it_has(string asked, string expected)
    {
        (IReadOnlyList<TestBuild>? builds, string? error) = await PlanAsync(asked.Split(' '));

        (error ?? string.Join(", ", builds!.Select(b => b.Name))).ShouldBe(expected);
    }

    [Fact]
    public async Task Test_projects_without_them_name_the_frameworks()
    {
        await PlanAsync("net10.0", "NET10.0");
        string b = _cli.Plain(_said.ToString());
        _said.GetStringBuilder().Clear();
        await PlanAsync("net9.0", "net10.0");

        Assert.Multiple(
            () => b.ShouldBe("B has none of the frameworks asked for (net10.0, NET10.0); it runs for its own, net9.0, net11.0-ios.\n"),
            () => _said.ToString().ShouldBeEmpty());
    }

    [Theory]
    [InlineData("all net10.0", "net11.0", "net10.0")]
    [InlineData("all", "net11.0", "net11.0")]
    [InlineData("net9.0 net10.0", "net11.0", "net9.0")]
    [InlineData("", null, null)]
    public void The_project_prefers_the_framework_asked_for(string asked, string? property, string? expected)
    {
        var properties = new Dictionary<string, string>();
        if (property is not null)
        {
            properties["TargetFramework"] = property;
        }

        FrameworkSelection selection = FrameworkRun.Selection(["a.dll"], properties, asked.Split(' ', StringSplitOptions.RemoveEmptyEntries));

        Assert.Multiple(
            () => selection.Preferred.ShouldBe(expected),
            () => selection.TestApplications.ShouldBe(["a.dll"]));
    }

    [Fact]
    public async Task A_test_project_that_cannot_be_read_is_not_said_to_target_nothing()
    {
        CliHost host = _cli.Host with { TestFrameworks = (_, _, _) => Task.FromResult(new TestProjectFrameworks([], [], [])) };

        (IReadOnlyList<TestBuild>? builds, string? error) = await FrameworkRun.PlanAsync(["a/A.csproj"], ["net10.0"], new Dictionary<string, string>(), host, new StepReporter(TextWriter.Null, false, host.Time), TestContext.Current.CancellationToken);

        Assert.Multiple(
            () => builds.ShouldBeNull(),
            () => error.ShouldBe("--framework net10.0: the target frameworks of A could not be read. This says why: dotnet build \"a/A.csproj\""));
    }

    [Fact]
    public void The_first_of_two_framework_properties_counts()
    {
        var properties = new Dictionary<string, string> { ["TargetFrameworks"] = "net8.0", ["TargetFramework"] = "net11.0", ["TARGETFRAMEWORK"] = "net10.0" };

        FrameworkRun.Selection([], properties, []).Preferred.ShouldBe("net11.0");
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
            () => output.ShouldNotContain("Shop.Tests has none"),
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
    public void Tests_are_one_group_when_the_build_of_one_of_them_is_not_known()
    {
        string project = _cli.PathOf("src", "Shop", "Shop.csproj");
        string known = _cli.PathOf("a", "Tests.dll");
        Directory.CreateDirectory(_cli.PathOf("a"));
        File.Copy(typeof(CliApp).Assembly.Location, _cli.PathOf("a", "Shop.dll"));

        Assert.Multiple(
            // One test project alone says nothing that needs a framework.
            () => FrameworkRun.ByFramework([known], a => a, project).ShouldHaveSingleItem().ShouldSatisfyAllConditions(g => g.Key.ShouldBeNull(), g => g.ShouldBe([known])),
            () => FrameworkRun.ByFramework([known, _cli.PathOf("b", "Tests.dll")], a => a, project).ShouldHaveSingleItem().ShouldSatisfyAllConditions(g => g.Key.ShouldBeNull(), g => g.Count().ShouldBe(2)),
            () => FrameworkRun.ByFramework(["x", known], a => a == "x" ? null : a, project).ShouldHaveSingleItem().Key.ShouldBeNull(),
            () => FrameworkRun.ByFramework([known, known], a => a, project).ShouldHaveSingleItem().Key.ShouldNotBeNull(),
            () => FrameworkRun.ByFramework(Array.Empty<string>(), a => a, project).ShouldBeEmpty());
    }

    [Theory]
    [InlineData("<A><AssemblyName>One</AssemblyName><AssemblyName> Two </AssemblyName><Other>Three</Other></A>", "Two")]
    [InlineData("<A><AssemblyName>$(MSBuildProjectName).Core</AssemblyName></A>", "Shop.Core")]
    [InlineData("<A><AssemblyName></AssemblyName></A>", "Shop")]
    [InlineData("<A />", "Shop")]
    public void The_name_of_a_projects_assembly(string project, string expected) =>
        FrameworkRun.AssemblyName(_cli.Write("src/Shop/Shop.csproj", project)).ShouldBe(expected);

    [Theory]
    [InlineData("net11.0", "", "", "  Shop: mutated for net11.0\n")]
    [InlineData("net11.0", "net10.0 net9.0", "", "  Shop: mutated for net11.0; code that only net10.0, net9.0 compiles has no mutants\n")]
    [InlineData("net11.0", "net10.0", "net10.0", "  Shop: mutated for net11.0, net10.0\n")]
    [InlineData(null, "", "", "")]
    public void Says_which_frameworks_were_mutated(string? framework, string others, string second, string expected)
    {
        using var output = new StringWriter();
        MutationBuildResult Of(string? name, Mutant mutant) => new()
        {
            ProjectName = "Shop", ProjectPath = "Shop.csproj", Language = "csharp", Mutants = [mutant], Timings = Timings(), TargetFramework = name,
            OtherTargetFrameworks = others.Split(' ', StringSplitOptions.RemoveEmptyEntries),
        };
        Mutant first = Mutant(1);

        FrameworkRun.Tell([Of(framework, first), .. second.Length > 0 ? [Of(second, Mutant(2))] : (MutationBuildResult[])[]], new StepReporter(output, false, _cli.Time));

        Assert.Multiple(
            () => _cli.Plain(output.ToString()).Replace("[#] ", "", StringComparison.Ordinal).ShouldBe(expected),
            () => first.TargetFramework.ShouldBe(framework));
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

    /// <summary>Shop for two frameworks, whose tests see different code: mutant 2 is only in the newer build.</summary>
    private void TwoBuilds(params string[] broken)
    {
        CliHost host = _cli.Host;
        _cli.Host = host with
        {
            BuildTests = async (project, properties, token, log) =>
            {
                string framework = properties["TargetFramework"];
                if (broken.Contains(framework))
                {
                    throw new InvalidOperationException($"{framework} is broken");
                }

                await host.BuildTests(project, properties, token, log);
                string folder = Directory.CreateDirectory(_cli.PathOf("tests", "Shop.Tests", "bin", framework)).FullName;
                File.Copy((framework == "net11.0" ? typeof(CliApp) : typeof(Assert)).Assembly.Location, Path.Combine(folder, "Shop.dll"), overwrite: true);
                return Path.Combine(folder, "Shop.Tests.dll");
            },
        };
    }

    private async Task<ReportProject> ProjectAsync()
    {
        await using FileStream stream = File.OpenRead(_cli.PathOf(".mutate", "mutate-report.json"));
        return (await MutationReport.ReadAsync(stream, TestContext.Current.CancellationToken))!.Projects.ShouldHaveSingleItem();
    }

    [Fact]
    public async Task The_builds_of_a_project_are_one_project_in_the_report()
    {
        TwoBuilds();
        int built = 0;
        _cli.Module.Build = request =>
        {
            built++;
            return new MutationBuildResult
            {
                ProjectName = built == 1 ? "Store" : "Later",
                ProjectPath = request.ProjectPath,
                Language = "csharp",
                Mutants = [Mutant(request.FirstMutantId), .. built == 1 ? [Mutant(request.FirstMutantId + 1, line: 4)] : (Mutant[])[]],
                EquivalentMutants = [new EquivalentMutant("Shop.cs", 7, "a.b", "equivalent.identity", "x", "y")],
                ArtifactPath = Path.Combine(request.OutputDirectory, "Shop.dll"),
                Timings = Timings(("load", 100 * built)),
                TargetFramework = built == 1 ? "net11.0" : "net8.0",
                LoadedFromCache = built == 1,
            };
        };

        (int exit, string output, string error) = await RunAsync("--framework", "all", "--timings");

        ReportProject project = await ProjectAsync();
        Assert.Multiple(
            () => (exit, error).ShouldBe((CliApp.Success, "")),
            () => (project.Name, project.Files.SelectMany(f => f.Mutants).Count(), project.EquivalentMutants!.Count).ShouldBe(("Store", 2, 1)),
            () => _cli.Module.Requests.Select(r => Path.GetFileName(r.OutputDirectory)).ShouldBe(["Shop-net11.0", "Shop-net8.0"]),
            () => project.ArtifactPath.ShouldBe(Path.Combine(_cli.Module.Requests[0].OutputDirectory, "Shop.dll")),
            // One line for both builds.
            () => output.Split('\n').Count(l => l == "  Store: mutated for net11.0, net8.0").ShouldBe(1),
            () => output.ShouldNotContain("mutated for net11.0\n"),
            () => output.ShouldContain("testing 3 mutants of 1 project(s) with 1 test project(s)", Case.Sensitive),
            () => output.ShouldContain("  Shop (net11.0)\n    load              100 ms\n  Shop (net8.0)\n    load              200 ms\n", Case.Sensitive),
            () => output.ShouldContain("  load                          100 ms\n  load                          200 ms\n", Case.Sensitive));
    }

    [Fact]
    public async Task A_run_for_several_frameworks_builds_its_tests_and_is_shown_live_once()
    {
        TwoBuilds();
        var dashboard = new FakeDashboard();
        _cli.Host = _cli.Host with { LiveConnection = dashboard.Connect, Http = () => new HttpClient(new NoNetwork()) };
        _cli.Variables[DashboardReporter.ApiKeyVariable] = "key";
        _cli.Module.Build = request => Result(request, "csharp", Mutant(request.FirstMutantId));

        (int exit, _, _) = await RunAsync("--framework", "all", "--dashboard-live", "--dashboard-url", "https://d", "--dashboard-project", "p", "--dashboard-version", "v");

        Assert.Multiple(
            () => exit.ShouldBe(CliApp.Success),
            () => _cli.BuiltTests.Count.ShouldBe(2),
            () => dashboard.Sent.OfType<LiveRunStart>().Count().ShouldBe(1));
    }

    [Fact]
    public async Task A_build_that_fails_costs_the_project()
    {
        TwoBuilds();
        _cli.Module.Build = request => request.FirstMutantId == 1
            ? Result(request, "csharp", Mutant(1))
            : throw new InvalidOperationException("no reference");

        (int exit, _, string error) = await RunAsync("--framework", "all");

        ReportProject project = await ProjectAsync();
        Assert.Multiple(
            () => (exit, error).ShouldBe((CliApp.Failure, "Shop (net8.0): Shop (net8.0) could not be loaded: no reference\n1 of 1 project(s) failed; the report has the others' results.\n")),
            () => project.Name.ShouldBe("Shop"),
            () => project.Errors.ShouldBe(["net8.0: Shop (net8.0) could not be loaded: no reference"]));
    }

    [Fact]
    public async Task Projects_that_fail_in_every_framework_count_once()
    {
        TwoBuilds();
        _cli.Module.Build = _ => throw new InvalidOperationException("no reference");

        (_, _, string error) = await RunAsync("--framework", "all");

        error.ShouldEndWith("\n1 of 1 project(s) failed; the report has the others' results.\n", Case.Sensitive);
    }

    [Fact]
    public async Task Tests_that_cannot_run_for_a_framework_cost_only_that_build()
    {
        TwoBuilds();
        _cli.Module.Build = request => Result(request, "csharp", Mutant(request.FirstMutantId));
        _cli.Host = _cli.Host with
        {
            DotnetRunner = options => new FakeRunner
            {
                Coverage = () => options.TestApplicationPath.Contains("net11.0", StringComparison.Ordinal)
                    ? new CoverageResult([Test("t", 1)], [])
                    : throw new InvalidOperationException("no host"),
            },
        };

        (int exit, _, _) = await RunAsync("--framework", "net11.0", "--framework", "net10.0");

        ReportProject project = await ProjectAsync();
        Assert.Multiple(
            () => exit.ShouldBe(CliApp.Failure),
            () => project.Errors.ShouldHaveSingleItem().ShouldStartWith("net8.0: ", Case.Sensitive));
    }

    [Fact]
    public async Task Each_build_gets_the_mutators_its_tests_are_for()
    {
        _cli.Write("tests/Shop.Tests/Shop.Tests.csproj", """<Project><ItemGroup><ProjectReference Include="../../src/Shop/Shop.csproj" /><PackageReference Include="CsCheck" /></ItemGroup></Project>""");
        TwoBuilds();
        _cli.Module.Build = request => Result(request, "csharp", Mutant(request.FirstMutantId));

        await RunAsync("--framework", "all");

        _cli.Module.Requests.Select(r => r.Filter.IncludeMutators.Contains("property.algebra.*")).ShouldBe([true, true]);
    }

    [Fact]
    public async Task Tests_that_did_not_build_for_a_framework_cost_the_project_too()
    {
        TwoBuilds(broken: "net9.0");
        _cli.Module.Build = request => Result(request, "csharp", Mutant(request.FirstMutantId));

        (int exit, _, string error) = await RunAsync("--framework", "net9.0", "--framework", "net10.0", "--framework", "net11.0");

        Assert.Multiple(
            () => exit.ShouldBe(CliApp.Failure),
            () => error.ShouldContain(": Shop.Tests (net9.0): net9.0 is broken\n1 of 1 project(s) failed", Case.Sensitive),
            () => error.Split('\n').Count(l => l.Contains("Shop.Tests (net9.0)", StringComparison.Ordinal)).ShouldBe(1));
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

    [Fact]
    public void The_reason_of_the_verdict_stays()
    {
        Mutant a = Mutant(1, MutantStatus.Survived);
        a.StatusReason = "static";
        Mutant b = a.WithId(2);
        b.Status = MutantStatus.NoCoverage;
        (a.TargetFramework, b.TargetFramework) = ("net11.0", "net10.0");

        FrameworkRun.Merge([[a], [b]]).ShouldHaveSingleItem().StatusReason.ShouldBe("net11.0: Survived; net10.0: NoCoverage. static");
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
