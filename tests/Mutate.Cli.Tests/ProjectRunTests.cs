using System.Globalization;
using MutateNet.Core;
using MutateNet.CSharp.Il;
using MutateNet.Mtp;
using static MutateNet.Cli.Tests.Fakes;

namespace MutateNet.Cli.Tests;

/// <summary>The run command on one C# project, with fake builds and tests: what it prints, what it asks for and how it ends.</summary>
public sealed class ProjectRunTests : IDisposable
{
    private readonly CliSandbox _cli = new();
    private readonly string _project;

    public ProjectRunTests() => _project = _cli.WriteShop();

    public void Dispose() => _cli.Dispose();

    private Task<(int Exit, string Output, string Error)> RunAsync(params string[] args) =>
        _cli.RunAsync(["--project", "src/Shop/Shop.csproj", "--concurrency", "1", "--reporter", "json", .. args]);

    private void Mutants(params Mutant[] mutants)
    {
        MutantStatus[] statuses = [.. mutants.Select(m => m.Status)];
        _cli.Module.Build = request =>
        {
            // A run leaves its verdicts on the mutants; the next one starts from what the module gives.
            for (int i = 0; i < mutants.Length; i++)
            {
                mutants[i].Status = statuses[i];
            }

            return Result(request, "csharp", mutants);
        };
    }

    private void Survives(params int[] mutants)
    {
        _cli.Runner.Coverage = () => new CoverageResult([Test("ShopTests.Compares", [.. Enumerable.Range(1, 100)])], []);
        _cli.Runner.Verdict = (id, tests) => mutants.Contains(id)
            ? new MutantRunResult(MutantStatus.Survived, null, TimeSpan.FromMilliseconds(3))
            : new MutantRunResult(MutantStatus.Killed, tests[0], TimeSpan.FromMilliseconds(3));
    }

    private static string Lines(string text, string from, string to)
    {
        int start = text.IndexOf(from, StringComparison.Ordinal);
        int end = text.IndexOf(to, start, StringComparison.Ordinal);
        return text[start..end];
    }

    [Fact]
    public async Task Prints_the_steps_and_a_summary_that_ends_on_the_verdict()
    {
        (int exit, string output, string error) = await _cli.RunAsync("--project", "src/Shop/Shop.csproj", "--concurrency", "1");

        Assert.Equal("", error);
        Assert.Equal("""
            mutate.net V: building Shop.Tests.csproj
            mutate.net V: loading Shop.csproj and placing mutants
            mutate.net V: testing 1 mutants with 1 host(s) per test project
              1/1 mutants tested (100%), 0s elapsed
            Project   Shop
            Tests     1, 1 mutants tested, 0 reused from earlier runs


            By group:
              rel               1

            Timings:
              load              120 ms
              emit               30 ms
              coverage #
              mutants #
              total               0 ms   cpu # alloc #
              Tool process: #

            Mutated assembly  ~/.mutate/Shop.dll
            Report            ~/.mutate/mutate-report.json
            Report            ~/.mutate/mutate-report.html

            Mutants   1: Killed 100.0% (1) · Survived 0% · No coverage 0%
            Not counted as mutants: Compile error 0
            Score     100.0% ✅ good: at or above high 80% (covered code: 100.0%)
            Threshold high 80% · low 60% · break off: passed

            """.ReplaceLineEndings("\n"), output);
        Assert.Equal(CliApp.Success, exit);
    }

    [Fact]
    public async Task Verbose_adds_the_paths_the_build_and_the_phases()
    {
        _cli.Module.Build = request => new MutationBuildResult
        {
            ProjectName = "Shop",
            ProjectPath = request.ProjectPath,
            Language = "csharp",
            Mutants = [Mutant(1)],
            ArtifactPath = "Shop.dll",
            EquivalentMutants = [new EquivalentMutant("Shop.cs", 7, "arith.multiply-to-divide", "equivalent.identity", "x * 1", "x / 1")],
            Timings = Timings(("load", 1234)),
        };

        (_, string output, _) = await RunAsync("--verbose");

        string[] lines = output[..output.IndexOf("Project   Shop", StringComparison.Ordinal)].Split('\n');
        Assert.Matches(@"^\[#\]   mutate\.net V on \.NET \d+\.\d+\.\d+, \d+ logical cores; tool start-up took \d+\.\d s$", lines[0]);
        Assert.Equal("""
            [#]   found 1 test project(s) in 0.0 s
            [#]   config: none
            [#]   project: ~/src/Shop/Shop.csproj
            [#]   test project: ~/tests/Shop.Tests/Shop.Tests.csproj
            [#] mutate.net V: building Shop.Tests.csproj
            [#]   dotnet build Shop.Tests.csproj
            [#]   finished building Shop.Tests.csproj in 0.0 s
            [#] mutate.net V: loading Shop.csproj and placing mutants
            [#]   finished loading Shop.csproj and placing mutants in 0.0 s
            [#]   load             1234 ms
            [#]   equivalent: Shop.cs:7  x * 1 -> x / 1  (arith.multiply-to-divide, equivalent.identity)
            [#] mutate.net V: testing 1 mutants with 1 host(s) per test project
            [#]   1/1 mutants tested (100%), 0s elapsed
            [#]   finished testing 1 mutants with 1 host(s) per test project in 0.0 s

            """.ReplaceLineEndings("\n"), string.Join('\n', lines[1..]));
        Assert.Contains("\n1 equivalent mutant filtered (identity 1); --keep-equivalent keeps them\n\nBy group:\n", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Lists_the_first_20_survivors_by_file_and_line_and_counts_the_groups()
    {
        Mutants(
        [
            .. Enumerable.Range(1, 20).Select(i => Mutant(i, line: 30 - i, file: "B.cs")),
            Mutant(21, file: "A.cs", line: 9, mutator: "bool.negate", original: "x", replacement: "!x"),
            Mutant(22, mutator: "bool.negate"),
            Mutant(23, mutator: "arith.plus-to-minus"),
            Mutant(24, mutator: "bool.negate"),
        ]);
        Survives([.. Enumerable.Range(1, 21)]);

        (_, string output, _) = await RunAsync();

        string[] expected =
        [
            "Survived:",
            "  A.cs:9  x -> !x  (bool.negate)",
            .. Enumerable.Range(10, 19).Select(line => $"  B.cs:{line}  a < b -> a <= b  (rel.lt-to-le)"),
            "  and 1 more, in the report",
            "",
            "",
            "By group:",
            "  rel              20",
            "  bool              3",
            "  arith             1",
            "",
            "",
        ];
        Assert.Equal(string.Join('\n', expected), Lines(output, "Survived:", "Timings:"));
        Assert.Contains("\nTests     1, 24 mutants tested, 0 reused from earlier runs\n\nSurvived:\n", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_few_survivors_are_all_listed()
    {
        Mutants(Mutant(1), Mutant(2));
        Survives(1);

        Lines((await RunAsync()).Output, "Survived:", "By group:").ShouldBe("Survived:\n  Shop.cs:3  a < b -> a <= b  (rel.lt-to-le)\n\n\n");
    }

    [Fact]
    public async Task The_tests_are_compiled_ahead_for_the_mutated_assembly()
    {
        (await RunAsync()).Exit.ShouldBe(0);

        (IReadOnlyList<string> applications, IReadOnlyCollection<string> mutated) = _cli.Precompiled.ShouldHaveSingleItem();
        Assert.Multiple(
            () => applications.ShouldBe([_cli.PathOf("tests", "Shop.Tests", "bin", "Shop.Tests.dll")]),
            () => mutated.ShouldBe(["Shop"]));
    }

    [Fact]
    public async Task A_dashboard_sees_the_run_live()
    {
        var dashboard = new FakeDashboard();
        _cli.Host = _cli.Host with { LiveConnection = dashboard.Connect, Http = () => new HttpClient(new NoNetwork()) };
        _cli.Variables[DashboardReporter.ApiKeyVariable] = " key ";
        Mutants(Mutant(1), Mutant(2));
        Survives(1);

        (int exit, _, _) = await RunAsync("--dashboard-live", "--dashboard-url", "https://d", "--dashboard-project", "p", "--dashboard-version", "v", "--dashboard-module", "m");

        LiveRunStart start = dashboard.Sent.OfType<LiveRunStart>().ShouldHaveSingleItem();
        LiveRunUpdate last = dashboard.Sent.OfType<LiveRunUpdate>().Last();
        Assert.Multiple(
            () => exit.ShouldBe(0),
            () => (dashboard.Connected!.Value.Item1, dashboard.Connected.Value.Item2).ShouldBe(("https://d", "key")),
            () => (start.Project, start.Version, start.Module).ShouldBe(("p", "v", "m")),
            () => start.Id.ShouldMatch("^[0-9a-f]{32}$"),
            () => (last.Done, last.ToTest, last.Counts.Killed, last.Counts.Survived).ShouldBe((2, 2, 1, 1)));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("  ")]
    public async Task Without_a_key_nothing_is_shown_live(string? key)
    {
        var dashboard = new FakeDashboard();
        _cli.Host = _cli.Host with { LiveConnection = dashboard.Connect, Http = () => new HttpClient(new NoNetwork()) };
        if (key is not null)
        {
            _cli.Variables[DashboardReporter.ApiKeyVariable] = key;
        }

        (int exit, _, string error) = await RunAsync("--dashboard-live", "--dashboard-url", "https://d", "--dashboard-project", "p", "--dashboard-version", "v");

        Assert.Multiple(
            () => (exit, error).ShouldBe((0, $"warning: dashboard upload skipped: set {DashboardReporter.ApiKeyVariable} to the dashboard's API key.\n")),
            () => dashboard.Connected.ShouldBeNull());
    }

    [Fact]
    public async Task A_dashboard_that_refuses_is_a_warning()
    {
        var dashboard = new FakeDashboard { Fail = _ => new LiveRefusedException("not here") };
        _cli.Host = _cli.Host with { LiveConnection = dashboard.Connect, Http = () => new HttpClient(new NoNetwork()) };
        _cli.Variables[DashboardReporter.ApiKeyVariable] = "key";

        (int exit, _, string error) = await RunAsync("--dashboard-live", "--dashboard-url", "https://d", "--dashboard-project", "p", "--dashboard-version", "v");

        Assert.Multiple(
            () => exit.ShouldBe(0),
            () => error.ShouldStartWith("warning: ", Case.Sensitive),
            () => error.ShouldContain("not here", Case.Sensitive));
    }

    [Fact]
    public async Task A_run_that_breaks_ends_the_live_view()
    {
        var dashboard = new FakeDashboard();
        _cli.Host = _cli.Host with { LiveConnection = dashboard.Connect, ArchitectureRunner = _ => throw new NotSupportedException() };
        _cli.Variables[DashboardReporter.ApiKeyVariable] = "key";
        _cli.Module.Build = _ => throw new NotSupportedException("Nobody thought of it.");

        await Should.ThrowAsync<NotSupportedException>(() => RunAsync("--dashboard-live", "--dashboard-url", "https://d", "--dashboard-project", "p", "--dashboard-version", "v"));

        await dashboard.Connection.Received().DisposeAsync();
    }

    [Fact]
    public async Task Tests_that_the_config_names_must_be_there()
    {
        _cli.Write("mutate.json", """{ "testProjects": ["none/**"] }""");

        (await RunAsync()).ShouldBe((CliApp.UsageError, "", "No test project matches 'none/**'.\n"));
    }

    [Fact]
    public async Task The_coverage_pass_counts_the_tests()
    {
        _cli.Runner.Coverage = () =>
        {
            _cli.RunnerOptions.First().CoverageProgress!(new CoverageProgress("Shop.Tests", 0, 5, 9));
            return new CoverageResult([Test("ShopTests.Compares", 1)], []);
        };

        (await RunAsync()).Output.ShouldContain("\n  Shop.Tests: 5 tests; coverage pass\n", Case.Sensitive);
    }

    [Fact]
    public async Task The_config_option_wins_over_a_stryker_config()
    {
        _cli.Write("stryker-config.json", """{ "stryker-config": { "project": "None.csproj" } }""");
        _cli.Write("mine.json", """{ "output": "mine" }""");

        (int exit, string output, _) = await RunAsync("--config", "mine.json");

        Assert.Multiple(
            () => exit.ShouldBe(0),
            () => output.ShouldContain("~/mine/mutate-report.json", Case.Sensitive));
    }

    [Fact]
    public async Task Without_tests_only_the_mutants_are_built_and_counted()
    {
        Mutants(Mutant(1), Mutant(2), Mutant(3, MutantStatus.CompileError), Mutant(4, MutantStatus.Ignored), Mutant(5, MutantStatus.Ignored));

        (int exit, string output, string error) = await RunAsync("--no-test");

        Assert.Equal((CliApp.Success, ""), (exit, error));
        Assert.Empty(_cli.BuiltTests);
        Assert.Empty(_cli.RunnerOptions);
        Assert.Equal("""
            mutate.net V: loading Shop.csproj and placing mutants
            Project   Shop
            Mutants   2 placed (not counted: 1 compile errors, 2 ignored)

            By group:
              rel               5

            Timings:
              load              120 ms
              emit               30 ms
              total               0 ms   cpu # alloc #
              Tool process: #

            Mutated assembly  ~/.mutate/Shop.dll
            Report            ~/.mutate/mutate-report.json

            """.ReplaceLineEndings("\n"), output);
    }

    [Fact]
    public async Task Nothing_to_test_is_no_test_run()
    {
        Mutants(Mutant(1, MutantStatus.CompileError));

        (int exit, string output, _) = await RunAsync();

        Assert.Equal(CliApp.Success, exit);
        Assert.Empty(_cli.RunnerOptions);
        Assert.DoesNotContain("Score", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Asks_the_module_for_the_project_the_output_folder_and_the_chosen_files_and_mutators()
    {
        await RunAsync("--output", "out", "--mutate", "A.cs", "--mutate", "!B.cs", "--exclude-mutator", "arith.*", "--property", "Configuration=Release", "--no-cache", "--il", "ALL", "--no-test");

        MutationBuildRequest request = Assert.Single(_cli.Module.Requests);
        Assert.Equal((_project, _cli.PathOf("out")), (request.ProjectPath, request.OutputDirectory));
        Assert.Equal(["A.cs"], request.Filter.IncludeFiles);
        Assert.Equal(["B.cs"], request.Filter.ExcludeFiles);
        Assert.Equal(["arith.*"], request.Filter.ExcludeMutators);
        Assert.Empty(request.ArchitectureTestApplications);
        DotnetModuleOptions options = Assert.Single(_cli.ModuleOptions);
        Assert.Equal(new KeyValuePair<string, string>("Configuration", "Release"), Assert.Single(options.Properties));
        Assert.Equal((false, IlMutationMode.All, null), (options.UseInputsCache, options.IlMutation, options.Session));

        await RunAsync("--no-test");

        Assert.Equal((true, IlMutationMode.Off), (_cli.ModuleOptions[1].UseInputsCache, _cli.ModuleOptions[1].IlMutation));
    }

    [Fact]
    public async Task Gives_the_runner_the_test_assembly_the_mutants_and_the_options()
    {
        Mutants(Mutant(1), Mutant(12), Mutant(3));

        await _cli.RunAsync("--project", _project, "--concurrency", "3", "--property-seed", "7", "--test-filter", "Name~Compares", "--keep-work", "--property", "A=B");

        MtpTestRunnerOptions options = Assert.Single(_cli.RunnerOptions);
        Assert.Equal(_cli.PathOf("tests", "Shop.Tests", "bin", "Shop.Tests.dll"), options.TestApplicationPath);
        Assert.Equal(_cli.PathOf(".mutate", "Shop.dll"), options.MutatedAssemblyPath);
        Assert.Equal(_cli.PathOf(".mutate", "work", "0"), options.WorkingDirectory);
        Assert.Equal((12, 3, null), (options.MutantCount, options.Concurrency, options.MaxConcurrency));
        Assert.Equal((7L, true, false), (options.PropertySeed, options.KeepWorkingDirectory, options.HitCountsVary));
        Assert.Equal("Name~Compares", options.TestFilter?.Expression);
        Assert.Null(options.LeaveOut);
        Assert.NotNull(options.Timings);
        (string project, IReadOnlyDictionary<string, string> properties) = Assert.Single(_cli.BuiltTests);
        Assert.Equal(_cli.PathOf("tests", "Shop.Tests", "Shop.Tests.csproj"), project);
        Assert.Equal("B", properties["A"]);
    }

    [Fact]
    public async Task The_runner_gets_the_source_file_of_each_mutant_for_the_fingerprints()
    {
        Mutants(Mutant(1), Mutant(12));

        await RunAsync();

        MtpTestRunnerOptions options = Assert.Single(_cli.RunnerOptions);
        Assert.Multiple(
            () => options.Dependencies.ShouldNotBeNull(),
            () => options.MutantFiles.Keys.Order().ShouldBe([1, 12]),
            () => options.MutantFiles[12].ShouldBe(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(_project)!, Mutant(12).FilePath))));
    }

    [Fact]
    public async Task Automatic_concurrency_starts_at_one_host_per_core_and_may_go_further()
    {
        (_, string output, _) = await _cli.RunAsync("--project", _project);

        MtpTestRunnerOptions options = Assert.Single(_cli.RunnerOptions);
        Assert.Equal((8, 24), (options.Concurrency, options.MaxConcurrency));
        Assert.Contains(
            string.Create(CultureInfo.InvariantCulture, $"mutate.net V: testing 1 mutants with {options.Concurrency} host(s) per test project (up to {options.MaxConcurrency} when the cores stay idle)\n"),
            output,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task Says_when_idle_cores_raised_the_number_of_hosts()
    {
        _cli.Runner.Coverage = () => new CoverageResult([Test("t", 1)], []) { HostCpuUtilization = 0.01 };

        (_, string output, _) = await _cli.RunAsync("--project", _project);

        Assert.Matches(@"(?m)^  the hosts kept 1% of the cores busy in the coverage pass: running \d+ at once instead of \d+ \(--concurrency fixes the number\)$", output);
    }

    [Fact]
    public async Task Every_test_project_that_references_the_project_is_built_and_run()
    {
        _cli.WriteTestProject("Shop.Api.Tests", "Shop");
        _cli.WriteTestProject("Other.Tests", "Other");

        await RunAsync();

        Assert.Equal(["Shop.Api.Tests", "Shop.Tests"], _cli.BuiltTests.Select(b => Path.GetFileNameWithoutExtension(b.Project)));
        Assert.Equal(["Shop.Api.Tests", "Shop.Tests"], _cli.RunnerOptions.Select(o => Path.GetFileNameWithoutExtension(o.TestApplicationPath)));
        Assert.Equal([_cli.PathOf(".mutate", "work", "0"), _cli.PathOf(".mutate", "work", "1")], _cli.RunnerOptions.Select(o => o.WorkingDirectory));
    }

    [Fact]
    public async Task Test_projects_come_from_the_command_line_before_the_config()
    {
        string api = _cli.WriteTestProject("Shop.Api.Tests", "Shop");
        string config = _cli.Write("config/mutate.json", """{ "project": "../src/Shop/Shop.csproj", "testProjects": ["../tests/Shop.Api.Tests/Shop.Api.Tests.csproj"], "output": "out" }""");

        await _cli.RunAsync("--config", config);
        await _cli.RunAsync("--config", "config/mutate.json", "--test-project", "tests/Shop.Tests/Shop.Tests.csproj");

        Assert.Equal([api, _cli.PathOf("tests", "Shop.Tests", "Shop.Tests.csproj")], _cli.BuiltTests.Select(b => b.Project));
        // The config's paths start from its own folder.
        Assert.All(_cli.Module.Requests, r => Assert.Equal((_project, _cli.PathOf("config", "out")), (r.ProjectPath, r.OutputDirectory)));
    }

    [Fact]
    public async Task No_test_project_is_a_usage_error()
    {
        Directory.Delete(_cli.PathOf("tests"), recursive: true);

        (int exit, string output, string error) = await RunAsync();

        Assert.Equal((CliApp.UsageError, ""), (exit, output));
        Assert.Equal("No test project references Shop.csproj. Pass one with --test-project, or --no-test to only build mutants.\n", error);
    }

    [Fact]
    public async Task Says_when_looking_for_test_projects_is_slow()
    {
        _cli.Time.Step = TimeSpan.FromSeconds(1.5);

        (_, string output, _) = await RunAsync();

        Assert.StartsWith("Searching for test projects took 1.5 s; list them under \"testProjects\" in mutate.json to skip it.\n", output, StringComparison.Ordinal);
        Assert.DoesNotContain("Searching", (await RunAsync("--test-project", "tests/Shop.Tests/Shop.Tests.csproj")).Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_test_project_that_does_not_build_ends_the_run()
    {
        _cli.TestBuildFailures["Shop.Tests"] = "Building Shop.Tests.csproj failed (exit code 1):\nCS1002";

        (int exit, string output, string error) = await RunAsync();

        Assert.Equal((CliApp.Failure, "Building Shop.Tests.csproj failed (exit code 1):\nCS1002\n"), (exit, error));
        Assert.Equal("mutate.net V: building Shop.Tests.csproj\n", output);
        Assert.Empty(_cli.Module.Requests);
    }

    [Fact]
    public async Task Started_on_a_test_project_it_mutates_the_one_project_that_references()
    {
        (int exit, string output, _) = await _cli.RunAsync("--project", "tests/Shop.Tests/Shop.Tests.csproj", "--test-project", "tests/Shop.Tests/Shop.Tests.csproj");
        Assert.Equal(CliApp.Success, exit); // Named .Tests alone, it is no test project for this rule: it is mutated itself.
        Assert.DoesNotContain("is a test project", output, StringComparison.Ordinal);

        _cli.Write("tests/Shop.Tests/Shop.Tests.csproj", """<Project><PropertyGroup><IsTestProject>true</IsTestProject></PropertyGroup><ItemGroup><ProjectReference Include="../../src/Shop/Shop.csproj" /></ItemGroup></Project>""");
        _cli.WriteTestProject("Shop.Api.Tests", "Shop");
        _cli.BuiltTests.Clear();

        (_, output, _) = await _cli.RunAsync("--project", "tests/Shop.Tests");

        Assert.StartsWith("Shop.Tests.csproj is a test project: mutating Shop.csproj, which it references.\nmutate.net V: building Shop.Tests.csproj\nmutate.net V: loading Shop.csproj", output, StringComparison.Ordinal);
        Assert.Equal(_cli.PathOf("tests", "Shop.Tests", "Shop.Tests.csproj"), Assert.Single(_cli.BuiltTests).Project);
        Assert.Equal(_project, _cli.Module.Requests[^1].ProjectPath);
    }

    [Fact]
    public async Task A_test_project_that_references_no_project_does_not_say_what_to_mutate()
    {
        _cli.Write("tests/Shop.Tests/Shop.Tests.fsproj", "<Project><PropertyGroup><IsTestProject>true</IsTestProject></PropertyGroup></Project>");

        (int exit, _, string error) = await _cli.RunAsync("--project", "tests/Shop.Tests/Shop.Tests.fsproj");

        Assert.Equal(CliApp.UsageError, exit);
        Assert.Equal("Shop.Tests.fsproj is a test project that references 0 projects. Pick the one to mutate with --project, or set \"project\" in mutate.json.\n", error);
    }

    [Fact]
    public async Task Property_based_tests_add_their_mutators_and_get_time_for_threads()
    {
        _cli.Write("tests/Shop.Tests/ShopTests.cs", "using CsCheck; class ShopTests { void M() => Gen.Int.SampleParallel(); }");

        (_, string output, _) = await RunAsync();

        Assert.StartsWith("CsCheck tests found: added the property.* mutators for algebra, parallel, stateful (--exclude-mutator property.* turns them off).\n", output, StringComparison.Ordinal);
        Assert.Equal(["property.algebra.*", "property.parallel.*", "property.stateful.*"], Assert.Single(_cli.Module.Requests).Filter.IncludeMutators);
        Assert.True(Assert.Single(_cli.RunnerOptions).HitCountsVary);
        Assert.True(Assert.Single(_cli.Runner.Runs).Timeout >= TimeSpan.FromSeconds(30));
    }

    [Fact]
    public async Task Time_limits_come_from_the_options()
    {
        await RunAsync("--timeout-ms", "700", "--timeout-factor", "3");

        // 10 ms of tests, times 3, plus 700 ms.
        Assert.Equal(TimeSpan.FromMilliseconds(730), Assert.Single(_cli.Runner.Runs).Timeout);
    }

    [Fact]
    public async Task Prints_what_became_of_the_module_warnings_and_il_mutants()
    {
        _cli.Module.Build = request => new MutationBuildResult
        {
            ProjectName = "Shop",
            ProjectPath = request.ProjectPath,
            Language = "csharp",
            Mutants = [Mutant(1), Mutant(2, origin: "il"), Mutant(3, origin: "il", file: "A.g.cs"), Mutant(4, origin: "il", file: "A.g.cs")],
            Warnings = ["one", "two"],
            Timings = Timings(),
        };

        (_, string output, string error) = await RunAsync("--no-test", "--il", "Generated");

        Assert.Equal("warning: one\nwarning: two\n", error);
        Assert.Contains("placing mutants\nIL mutation (generated): 3 mutants in 2 files\nProject   Shop\n", output, StringComparison.Ordinal);
        Assert.DoesNotContain("Mutated assembly", output, StringComparison.Ordinal);
        Assert.DoesNotContain("IL mutation", (await RunAsync("--no-test")).Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_module_that_fails_still_writes_the_report_and_prints_up_to_20_errors()
    {
        _cli.Module.Build = request => new MutationBuildResult
        {
            ProjectName = "Shop",
            ProjectPath = request.ProjectPath,
            Language = "csharp",
            Mutants = [Mutant(1)],
            ArtifactPath = "Shop.dll",
            Errors = [.. Enumerable.Range(1, 21).Select(i => $"CS{i}")],
            Timings = Timings(),
        };

        (int exit, _, string error) = await RunAsync();

        Assert.Equal(CliApp.Failure, exit);
        Assert.Equal(string.Concat(Enumerable.Range(1, 20).Select(i => $"CS{i}\n")), error);
        Assert.Empty(_cli.RunnerOptions);
        Assert.True(File.Exists(_cli.PathOf(".mutate", "mutate-report.json")));
    }

    [Fact]
    public async Task A_filter_that_matches_no_test_is_a_usage_error()
    {
        _cli.Runner.Coverage = () => new CoverageResult([], []) { Discovered = 12 };

        (int exit, _, string error) = await RunAsync("--test-filter", "Name=Nope");

        Assert.Equal(CliApp.UsageError, exit);
        Assert.Equal("--test-filter \"Name=Nope\" matches none of the 12 tests found. Check the names with 'dotnet test --list-tests', or loosen the filter.\n", error);
    }

    [Theory]
    [InlineData(null, "")]
    [InlineData("expected 5", "ShopTests.Broken:\n    expected 5\n")]
    public async Task Tests_that_fail_without_a_mutant_end_the_run(string? message, string said)
    {
        _cli.Runner.Coverage = () => new CoverageResult([Test("ShopTests.Broken") with { Passed = false, FailureMessage = message }], []);

        (int exit, _, string error) = await RunAsync();

        Assert.Equal(CliApp.Failure, exit);
        Assert.Equal("Tests fail without any mutant active: ShopTests.Broken\n" + said + "Fix the failing tests first: a mutant can only be judged against a passing test suite.\n", error);
    }

    public static TheoryData<Exception> RunnerFailures =>
    [
        new HostFailedException("the host died"),
        new JavaScript.TestServerFailedException("the server died"),
        new Rust.RustRunFailedException("cargo died"),
        new Go.GoRunFailedException("go died"),
        new Python.PythonRunFailedException("python died"),
        new Compiled.CompiledRunFailedException("wasm died"),
    ];

    [Theory]
    [MemberData(nameof(RunnerFailures), DisableDiscoveryEnumeration = true)]
    public async Task A_test_process_that_fails_ends_the_run_with_its_message(Exception failure)
    {
        _cli.Runner.Coverage = () => throw failure;

        (int exit, _, string error) = await RunAsync();

        Assert.Equal((CliApp.Failure, failure.Message + "\n"), (exit, error));
    }

    [Fact]
    public async Task The_folder_of_the_sandboxes_goes_away_once_it_is_empty()
    {
        string work = _cli.PathOf(".mutate", "work");
        _cli.Write(".mutate/work/0/left-behind.dll");
        _cli.Runner.Coverage = () =>
        {
            Assert.False(Directory.Exists(work)); // A crashed run's sandboxes are deleted first.
            Directory.CreateDirectory(work);
            return new CoverageResult([Test("t", 1)], []);
        };

        await RunAsync();
        Assert.False(Directory.Exists(work));

        _cli.Runner.Coverage = () =>
        {
            _cli.Write(".mutate/work/0/kept.dll");
            return new CoverageResult([Test("t", 1)], []);
        };
        await RunAsync("--no-result-cache");
        Assert.True(File.Exists(Path.Combine(work, "0", "kept.dll")));
    }

    [Fact]
    public async Task Timings_print_the_breakdown_after_the_summary()
    {
        Assert.DoesNotContain("Phase timings", (await RunAsync()).Output, StringComparison.Ordinal);
        Assert.Contains("break off: passed\nPhase timings (wall clock):\n", (await RunAsync("--timings")).Output, StringComparison.Ordinal);

        _cli.Write("mutate.json", """{ "timings": true }""");
        Assert.Contains("Phase timings (wall clock):\n", (await RunAsync()).Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_github_reporter_reads_the_hosts_environment()
    {
        Survives(1);
        _cli.Variables["GITHUB_ACTIONS"] = "true";
        _cli.Variables["GITHUB_STEP_SUMMARY"] = _cli.PathOf("summary.md");

        (_, string output, _) = await RunAsync("--reporter", "github");

        Assert.Contains("\n::warning file=src/Shop/Shop.cs,line=3,col=5,endLine=3,title=Survived mutant%3A rel.lt-to-le::Mutant 1 survived: a < b -> a <= b (rel.lt-to-le). No test failed with this change.\n", output, StringComparison.Ordinal);
        Assert.Contains("Report            ~/summary.md\n", output, StringComparison.Ordinal);
        Assert.StartsWith("## Mutation testing", _cli.Read("summary.md"), StringComparison.Ordinal);
        Assert.DoesNotContain("::warning", (await RunAsync()).Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Exit_codes_follow_the_score_the_survivors_and_the_budget()
    {
        Mutants(Mutant(1), Mutant(2), Mutant(3), Mutant(4));
        Survives(1, 2, 3);

        Assert.Equal((CliApp.ScoreBelowBreak, "Mutation score 25.00% is below the break threshold of 30%. Exiting with code 3.\n"), await ExitAsync("--break-at", "30"));
        Assert.Equal((CliApp.SurvivorsFound, "3 mutant(s) survived and --fail-on-survivors is set. Exiting with code 5.\n"), await ExitAsync("--fail-on-survivors"));
        Assert.Equal(CliApp.Success, (await ExitAsync()).Exit);
        _cli.Write("mutate.json", """{ "failOnSurvivors": true }""");
        Assert.Equal(CliApp.SurvivorsFound, (await ExitAsync()).Exit);
        (int exit, string error) = await ExitAsync("--max-mutants", "1", "--no-result-cache");
        Assert.Equal(CliApp.Incomplete, exit);
        Assert.StartsWith("The run is incomplete (", error, StringComparison.Ordinal);
        Assert.Contains("--max-mutants 1 left 3 untested", error, StringComparison.Ordinal);

        async Task<(int Exit, string Error)> ExitAsync(params string[] args)
        {
            (int code, _, string message) = await RunAsync(args);
            return (code, message);
        }
    }

    [Fact]
    public async Task An_incomplete_run_says_so_in_the_summary()
    {
        Mutants(Mutant(1), Mutant(2));
        Survives();

        (_, string output, _) = await RunAsync("--max-mutants", "1");

        Assert.Matches(@"Tests     1, 1 mutants tested, 0 reused from earlier runs\nINCOMPLETE .*--max-mutants 1 left 1 untested.* The score covers only the mutants that were tested\.\n", output);
    }

    [Fact]
    public async Task Static_mutants_and_confirmed_kills_have_a_line_each()
    {
        _cli.Runner.Coverage = () => new CoverageResult([Test("t")], [1]);
        _cli.Runner.Verdict = (id, tests) => id == 0 ? new MutantRunResult(MutantStatus.Survived, null, TimeSpan.Zero) : new MutantRunResult(MutantStatus.Killed, tests[0], TimeSpan.FromMilliseconds(3));

        (_, string output, _) = await RunAsync("--confirm-kills");

        Assert.Matches(@"\nStatic    1 static mutant.*\nConfirmed 1 kills confirmed on the original code in \d+\.\d s; no killing test failed without its mutant\.\n", output);
    }

    [Fact]
    public async Task Json_puts_progress_on_stderr_and_the_result_on_stdout()
    {
        (int exit, string output, string error) = await RunAsync("--format", "json");

        Assert.Equal(CliApp.Success, exit);
        Assert.StartsWith("""{"tool":"mutate.net","version":"V","exitCode":0,"result":"passed","complete":true,"incompleteReasons":[],"kind":"project","target":"~/src/Shop/Shop.csproj","score":100,"scoringRule":2,"coveredScore":100,"thresholds":{"high":80,"low":60,"break":0,"level":"good","passed":true},""", output, StringComparison.Ordinal);
        Assert.Contains("\"tests\":1,\"tested\":1,\"reused\":0,\"durationMs\":0,\"reports\":[\"~/.mutate/mutate-report.json\"],\"survivors\":[]}\n", output, StringComparison.Ordinal);
        Assert.StartsWith("mutate.net V: building Shop.Tests.csproj\n", error, StringComparison.Ordinal);
        Assert.EndsWith("break off: passed\n", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_config_can_choose_the_format_and_the_command_line_wins()
    {
        _cli.Write("mutate.json", """{ "format": "json" }""");
        Assert.StartsWith("{\"tool\"", (await RunAsync()).Output, StringComparison.Ordinal);
        Assert.StartsWith("mutate.net V", (await RunAsync("--format", "text")).Output, StringComparison.Ordinal);

        _cli.Write("mutate.json", """{ "format": "xml" }""");
        Assert.Equal((CliApp.UsageError, "", "Unknown format 'xml' in mutate.json. Use text or json.\n"), await RunAsync());
        Assert.Equal((CliApp.UsageError, "", "Unknown format 'yaml'. Use text or json.\n"), await RunAsync("--format", "yaml"));
    }

    [Fact]
    public async Task A_cancelled_run_is_incomplete()
    {
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        var output = new StringWriter();
        var error = new StringWriter();

        int exit = await CliApp.RunAsync(["--project", _project, "--no-test", "--format", "json"], "mutate", output, error, _cli.Host, cancellation.Token);

        Assert.Equal(CliApp.Incomplete, exit);
        Assert.EndsWith("Cancelled. Exiting with code 4.\n", _cli.Plain(error.ToString()), StringComparison.Ordinal);
        Assert.Contains("\"exitCode\":4,\"result\":\"incomplete\",\"complete\":false,\"incompleteReasons\":[\"cancelled\"]", output.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Architecture_tests_run_apart_against_the_original_assembly()
    {
        var architecture = new FakeRunner { Coverage = () => new CoverageResult([Test("Rules.Layers", 2)], []) };
        ArchitectureTestRunnerOptions? options = null;
        _cli.Host = _cli.Host with
        {
            ArchitectureRunner = o =>
            {
                options = o;
                return architecture;
            },
        };
        var variants = new FakeVariants();
        _cli.Module.Build = request => new MutationBuildResult
        {
            ProjectName = "Shop",
            ProjectPath = request.ProjectPath,
            Language = "csharp",
            Mutants = [Mutant(1), Mutant(2, mutator: "arch.unseal", origin: "architecture")],
            ArtifactPath = "Shop.dll",
            Variants = variants,
            Timings = Timings(),
        };

        (_, string output, _) = await RunAsync("--architecture-tests", "Name~Layers", "--test-filter", "Name~e", "--keep-work");

        string application = _cli.PathOf("tests", "Shop.Tests", "bin", "Shop.Tests.dll");
        Assert.Equal([application], Assert.Single(_cli.Module.Requests).ArchitectureTestApplications);
        Assert.Contains("placing mutants\nArchitecture tests in Shop.Tests: run on their own against 1 arch.* mutants\n", output, StringComparison.Ordinal);
        Assert.NotNull(options);
        Assert.Equal((application, _cli.PathOf(".mutate", "work", "0-architecture")), (options.TestApplicationPath, options.WorkingDirectory));
        Assert.Same(variants, Assert.Single(options.Variants));
        Assert.Equal(("Name~e", true, 1), (options.TestFilter?.Expression, options.KeepWorkingDirectory, options.Concurrency));
        Func<DiscoveredTest, bool> leaveOut = Assert.Single(_cli.RunnerOptions).LeaveOut!;
        Assert.True(leaveOut(new DiscoveredTest("1", "Layers", ClassName: "Rules", MethodName: "Layers")));
        Assert.False(leaveOut(new DiscoveredTest("2", "Other", ClassName: "Rules", MethodName: "Other")));
        Assert.Equal(2, Assert.Single(architecture.Runs).Mutant);
    }

    [Fact]
    public async Task Progress_shows_every_tenth_of_the_mutants_and_the_time_left()
    {
        Mutants([.. Enumerable.Range(1, 20).Select(i => Mutant(i))]);
        Survives();
        Func<int, IReadOnlyList<string>, MutantRunResult> verdict = _cli.Runner.Verdict;
        _cli.Runner.Verdict = (id, tests) =>
        {
            _cli.Time.Advance(TimeSpan.FromSeconds(1));
            return verdict(id, tests);
        };

        (_, string output, _) = await RunAsync();

        Assert.Equal(
            """
              2/20 mutants tested (10%), 2s elapsed, about 18s left
              4/20 mutants tested (20%), 4s elapsed, about 16s left
              6/20 mutants tested (30%), 6s elapsed, about 14s left
              8/20 mutants tested (40%), 8s elapsed, about 12s left
              10/20 mutants tested (50%), 10s elapsed, about 10s left
              12/20 mutants tested (60%), 12s elapsed, about 8s left
              14/20 mutants tested (70%), 14s elapsed, about 6s left
              16/20 mutants tested (80%), 16s elapsed, about 4s left
              18/20 mutants tested (90%), 18s elapsed, about 2s left
              20/20 mutants tested (100%), 20s elapsed

            """.ReplaceLineEndings("\n"),
            string.Concat(output.Split('\n').Where(l => l.Contains("mutants tested (", StringComparison.Ordinal)).Select(l => l + "\n")));
        Assert.Contains("  finished testing 20 mutants with 1 host(s) per test project in 20.0 s\n", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_config_is_named_when_verbose_and_the_command_line_wins_over_it()
    {
        _cli.Write("mutate.json", """{ "failOnSurvivors": true, "since": "nope", "jsEngine": "x", "checker": "x", "testCommand": "x" }""");
        Survives(1);
        GitRepository.Commit(_cli.Root);

        (int exit, string output, string error) = await RunAsync("--verbose", "--since", "HEAD", "--force", "--fail-on-survivors", "--js-engine", "rust", "--checker", "none");

        Assert.Contains("[#]   config: ~/mutate.json\n", output, StringComparison.Ordinal);
        Assert.Equal((0, ""), (exit, error));

        // In scope by its changed source, the mutant survives; the flag counts once however often it is given.
        _cli.Write("src/Shop/Shop.cs", "class Shop;");
        (exit, _, error) = await RunAsync("--since", "HEAD", "--fail-on-survivors", "--js-engine", "rust", "--checker", "none");
        Assert.Equal(CliApp.SurvivorsFound, exit);
        Assert.StartsWith("1 mutant", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Builds_are_logged_only_when_verbose()
    {
        var logs = new List<bool>();
        Func<string, IReadOnlyDictionary<string, string>, CancellationToken, Action<string>?, Task<string>> build = _cli.Host.BuildTests;
        _cli.Host = _cli.Host with
        {
            BuildTests = (project, properties, token, log) =>
            {
                logs.Add(log is not null);
                return build(project, properties, token, log);
            },
        };

        await RunAsync();
        await RunAsync("--verbose");

        Assert.Equal([false, true], logs);
    }

    [Fact]
    public async Task Mutants_without_a_verdict_are_tested_beside_those_that_did_not_compile()
    {
        Mutants(Mutant(1, MutantStatus.CompileError), Mutant(2));
        _cli.Runner.Coverage = () => new CoverageResult([Test("ShopTests.Compares", 2)], []);

        await RunAsync();

        Assert.Equal(2, Assert.Single(_cli.Runner.Runs).Mutant);
    }

    [Fact]
    public async Task The_report_has_when_the_run_started_and_ended()
    {
        _cli.Time.Step = TimeSpan.FromSeconds(1);

        // A search for the test projects that takes one second is not slow yet.
        Assert.DoesNotContain("Searching for test projects", (await RunAsync()).Output, StringComparison.Ordinal);

        System.Text.Json.JsonElement report = System.Text.Json.JsonElement.Parse(_cli.Read(".mutate/mutate-report.json"));
        Assert.True(report.GetProperty("startedAt").GetDateTimeOffset() < report.GetProperty("endedAt").GetDateTimeOffset());
    }

    [Fact]
    public async Task The_timings_include_the_modules_phases()
    {
        (_, string output, _) = await RunAsync("--timings");

        Assert.Contains("load", output[output.IndexOf("Phase timings", StringComparison.Ordinal)..], StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_memory_the_tool_used_is_in_megabytes()
    {
        using var output = new StringWriter();
        await CliApp.RunAsync(["--project", "src/Shop/Shop.csproj", "--reporter", "json"], "mutate", output, TextWriter.Null, _cli.Host, TestContext.Current.CancellationToken);

        string peak = System.Text.RegularExpressions.Regex.Match(output.ToString(), @"peak working set (\d+\.\d) MB").Groups[1].Value;
        Assert.InRange(double.Parse(peak, CultureInfo.InvariantCulture), 10, 100_000);
    }

    [Fact]
    public async Task The_asked_framework_goes_to_the_tests_and_is_a_wish_for_the_project()
    {
        _cli.Module.Build = request => new MutationBuildResult
        {
            ProjectName = "Shop",
            ProjectPath = request.ProjectPath,
            Language = "csharp",
            Mutants = [Mutant(1)],
            ArtifactPath = Path.Combine(request.OutputDirectory, "Shop.dll"),
            Timings = Timings(("load", 1)),
            TargetFramework = "net10.0",
            OtherTargetFrameworks = ["net10.0-android", "net11.0"],
        };

        (int exit, string output, string error) = await RunAsync("--property", "TargetFramework=net10.0", "--property", "A=1");

        Assert.True(exit == CliApp.Success, output + error);
        Assert.Contains("  Shop: mutated for net10.0; code that only net10.0-android, net11.0 compiles has no mutants\n", (output + error).ReplaceLineEndings("\n"), StringComparison.Ordinal);
        Assert.Equal("net10.0", _cli.BuiltTests[0].Properties["TargetFramework"]);
        MutationBuildRequest request = _cli.Module.Requests[0];
        Assert.Equal("net10.0", request.Frameworks.Preferred);
        Assert.Single(request.Frameworks.TestApplications);
        // As a property it would be forced on every project that this one references too.
        Assert.Equal(["A"], _cli.ModuleOptions[0].Properties.Keys);
    }
}
