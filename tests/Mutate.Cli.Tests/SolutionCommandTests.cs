using System.Text.Json;
using MutateNet.Core;
using MutateNet.CSharp.Il;
using MutateNet.Mtp;
using static MutateNet.Cli.Tests.Fakes;

namespace MutateNet.Cli.Tests;

/// <summary>The run command on a solution, with fake builds and tests; <see cref="SolutionRunTests"/> does it for real.</summary>
public sealed class SolutionCommandTests : IDisposable
{
    private readonly CliSandbox _cli = new();
    private readonly Dictionary<string, FakeRunner> _runners = [];
    private readonly List<(string Solution, IReadOnlyDictionary<string, string> Properties)> _solutionBuilds = [];
    private readonly List<(string Project, IReadOnlyDictionary<string, string> Properties)> _targetPaths = [];
    private (int ExitCode, string Output) _solutionBuild = (0, "");

    /// <summary>
    /// Shop.slnx with the projects Bills and Shop, two mutants each (Bills 1 and 2, Shop 3 and 4), and a test project for
    /// each. Bills.Tests kills its first mutant only.
    /// </summary>
    public SolutionCommandTests()
    {
        _cli.Host = _cli.Host with
        {
            BuildSolution = (solution, properties, _, log) =>
            {
                log?.Invoke("dotnet build " + Path.GetFileName(solution));
                _solutionBuilds.Add((solution, properties));
                return Task.FromResult(_solutionBuild);
            },
            BuiltTargetPath = (project, properties, _) =>
            {
                _targetPaths.Add((project, properties));
                return Task.FromResult<string?>(CliSandbox.ApplicationOf(project));
            },
        };
        Project("Shop");
        Project("Bills");
        Tests("Shop.Tests", "Shop");
        Tests("Bills.Tests", "Bills");
        Solution("src/Bills/Bills.csproj", "src/Shop/Shop.csproj", "tests/Bills.Tests/Bills.Tests.csproj", "tests/Shop.Tests/Shop.Tests.csproj");
        _cli.Module.Build = request => Result(request, "csharp", Two(request));
        Runner("Bills.Tests", "Bills.Adds", [1, 2], killed: [1]);
        Runner("Shop.Tests", "Shop.Compares", [3, 4], killed: [3, 4]);
    }

    private static Mutant[] Two(MutationBuildRequest request)
    {
        string file = Path.GetFileNameWithoutExtension(request.ProjectPath) + ".cs";
        return [Mutant(request.FirstMutantId, file: file), Mutant(request.FirstMutantId + 1, file: file, line: 4)];
    }

    public void Dispose() => _cli.Dispose();

    private void Project(string name) => _cli.Write($"src/{name}/{name}.csproj", "<Project />");

    /// <summary>A test project whose output holds the assemblies of the projects it references.</summary>
    private void Tests(string name, params string[] references)
    {
        _cli.WriteTestProject(name, references);
        foreach (string reference in references)
        {
            _cli.Write($"tests/{name}/bin/{reference}.dll");
        }
    }

    private void Solution(params string[] projects) =>
        _cli.Write("Shop.slnx", $"<Solution>{string.Concat(projects.Select(p => $"<Project Path=\"{p}\" />"))}</Solution>");

    private FakeRunner Runner(string application, string test, int[] covers, int[] killed)
    {
        var runner = new FakeRunner
        {
            Coverage = () => new CoverageResult([Test(test, covers) with { Fingerprint = "unchanged" }], []),
            Verdict = (id, tests) => killed.Contains(id)
                ? new MutantRunResult(MutantStatus.Killed, tests[0], TimeSpan.FromMilliseconds(3))
                : new MutantRunResult(MutantStatus.Survived, null, TimeSpan.FromMilliseconds(3)),
        };
        _runners[application] = runner;
        _cli.Runners[application] = runner;
        return runner;
    }

    private Task<(int Exit, string Output, string Error)> RunAsync(params string[] args) =>
        _cli.RunAsync(["--solution", "Shop.slnx", "--concurrency", "1", "--reporter", "json", .. args]);

    private static string Until(string text, string marker) => text[..text.IndexOf(marker, StringComparison.Ordinal)];

    [Fact]
    public async Task Prints_the_steps_and_a_line_per_project()
    {
        (int exit, string output, string error) = await RunAsync();

        Assert.Equal("", error);
        Assert.Equal("""
            mutate.net V: Shop.slnx: mutating 2 project(s) with 2 test project(s)
            mutate.net V: building Shop.slnx
            mutate.net V: loading Bills.csproj and placing mutants
            mutate.net V: loading Shop.csproj and placing mutants
            mutate.net V: testing 4 mutants of 2 project(s) with 2 test project(s), 1 host(s) at once
              1/4 tested
              2/4 tested
              3/4 tested
              4/4 tested
            Solution  Shop.slnx, 2 project(s)
              Bills         2 mutants      1 killed      0 stopped      1 survived  score  50.0%
              Shop          2 mutants      2 killed      0 stopped      0 survived  score 100.0%
            Mutants   4: Killed 75.0% (3) · Survived 25.0% (1) · No coverage 0%
            Not counted as mutants: Compile error 0
            Score     75.0% ⚠ warning: between low 60% and high 80% (covered code: 75.0%)
            Threshold high 80% · low 60% · break off: passed
            Tests     2, 4 mutants tested, 0 reused from earlier runs

            Survived:
              Bills/Bills.cs:4  a < b -> a <= b  (rel.lt-to-le)

            Timings:
              Bills
                load              120 ms
                emit               30 ms
              Shop
                load              120 ms
                emit               30 ms
              coverage #
              mutants #
              total               0 ms   cpu # alloc #

            Report            ~/.mutate/mutate-report.json

            """.ReplaceLineEndings("\n"), output);
        Assert.Equal(CliApp.Success, exit);
        Assert.Equal([_cli.PathOf("Shop.slnx")], _solutionBuilds.Select(b => b.Solution));
        Assert.Empty(_cli.BuiltTests);
        (IReadOnlyList<string> applications, IReadOnlyCollection<string> mutatedNames) = Assert.Single(_cli.Precompiled);
        Assert.Equal(["Bills.Tests.dll", "Shop.Tests.dll"], applications.Select(Path.GetFileName));
        Assert.Equal(["Bills", "Shop"], mutatedNames);
        Assert.Equal(["Bills.Tests.dll"], _cli.Module.Requests[0].Frameworks.TestApplications.Select(Path.GetFileName));
    }

    [Fact]
    public async Task Verbose_adds_the_paths_the_builds_and_the_phases()
    {
        _cli.Write("src/Other/Other.vbproj");
        Solution("src/Shop/Shop.csproj", "src/Bills/Bills.csproj", "src/Other/Other.vbproj", "src/Gone/Gone.csproj", "tests/Shop.Tests/Shop.Tests.csproj");
        _cli.Module.Build = request => new MutationBuildResult
        {
            ProjectName = "Shop",
            ProjectPath = request.ProjectPath,
            Language = "csharp",
            Mutants = [Mutant(1)],
            ArtifactPath = Path.Combine(request.OutputDirectory, "Shop.dll"),
            EquivalentMutants = [new EquivalentMutant("Shop.cs", 7, "arith.multiply-to-divide", "equivalent.identity", "x * 1", "x / 1")],
            Warnings = ["careful"],
            Timings = Timings(("load", 1234)),
        };
        Runner("Shop.Tests", "Shop.Compares", [1], [1]);

        (_, string output, string error) = await RunAsync("--verbose", "--project-filter", "!src/Bills/**");

        Assert.Equal("warning: Shop: careful\n", error);
        Assert.Equal("""
              skipped Other.vbproj: only C# and F# projects are mutated
            Shop.slnx lists src/Gone/Gone.csproj, which does not exist; skipped.
              skipped Bills.csproj: left out by the project filter
              config: none
              solution: ~/Shop.slnx
              project: ~/src/Shop/Shop.csproj (tests: Shop.Tests)
            mutate.net V: Shop.slnx: mutating 1 project(s) with 1 test project(s)
            mutate.net V: building Shop.slnx
              dotnet build Shop.slnx
              finished building Shop.slnx in 0.0 s
            mutate.net V: loading Shop.csproj and placing mutants
              finished loading Shop.csproj and placing mutants in 0.0 s
              load             1234 ms
              equivalent: Shop/Shop.cs:7  x * 1 -> x / 1  (arith.multiply-to-divide, equivalent.identity)
              test project: ~/tests/Shop.Tests/Shop.Tests.csproj (Shop)
            mutate.net V: testing 1 mutants of 1 project(s) with 1 test project(s), 1 host(s) at once
              1/1 tested
              finished testing 1 mutants of 1 project(s) with 1 test project(s), 1 host(s) at once in 0.0 s

            """.ReplaceLineEndings("\n"), Until(output, "Solution  ").Replace("[#] ", "", StringComparison.Ordinal)[(output.IndexOf('\n', StringComparison.Ordinal) + 1 - "[#] ".Length)..]);
        Assert.Contains("score 100.0%\n1 equivalent mutant filtered (identity 1); --keep-equivalent keeps them\nMutants   1:", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Each_project_gets_a_folder_and_ids_of_its_own()
    {
        _cli.Write("old/shop/SHOP.csproj", "<Project />");
        _cli.Write("older/Shop/Shop.csproj", "<Project />");
        _cli.Write("older/Shop/x.cs");
        Solution("src/Bills/Bills.csproj", "src/Shop/Shop.csproj", "old/shop/SHOP.csproj", "older/Shop/Shop.csproj");

        (int exit, string output, string error) = await RunAsync("--no-test", "--no-cache", "--il", "all", "--property", "A=b", "--mutate", "x.cs");

        Assert.Equal((0, ""), (exit, error));
        Assert.Equal(
            [("Bills", 1), ("Shop", 3), ("SHOP-2", 5), ("Shop-3", 7)],
            _cli.Module.Requests.Select(r => (Path.GetRelativePath(_cli.PathOf(".mutate", "projects"), r.OutputDirectory), r.FirstMutantId)));
        Assert.All(_cli.Module.Requests, r => Assert.Equal(["x.cs"], r.Filter.IncludeFiles));
        Assert.All(_cli.Module.Requests, r => Assert.Empty(r.ArchitectureTestApplications));
        DotnetModuleOptions options = Assert.Single(_cli.ModuleOptions);
        Assert.Equal((false, IlMutationMode.All, "b"), (options.UseInputsCache, options.IlMutation, options.Properties["A"]));
        Assert.NotNull(options.Session);
        Assert.Contains("mutate.net V: Shop.slnx: mutating 4 project(s)\nmutate.net V: loading Bills.csproj", output, StringComparison.Ordinal);
        Assert.Contains("score    n/a\nMutants   8 placed (not counted: 0 compile errors, 0 ignored)\n\nTimings:\n", output, StringComparison.Ordinal);
        Assert.DoesNotContain("coverage #", output, StringComparison.Ordinal);
        Assert.Empty(_solutionBuilds);
        Assert.Empty(_cli.RunnerOptions);
    }

    [Fact]
    public async Task The_compiler_inputs_are_cached_unless_told_otherwise()
    {
        await RunAsync();

        DotnetModuleOptions options = Assert.Single(_cli.ModuleOptions);
        Assert.Equal((true, IlMutationMode.Off), (options.UseInputsCache, options.IlMutation));
    }

    [Theory]
    [InlineData("src/Shop/*", "Shop")]
    [InlineData("Shop.csproj", "Shop")]
    [InlineData("Shop , Bills", "Bills Shop")]
    [InlineData("!Shop", "Bills")]
    [InlineData("*,!Bills.csproj", "Shop")]
    public async Task The_project_filter_comes_from_the_command_line_or_the_config(string filter, string projects)
    {
        await RunAsync("--no-test", "--project-filter", filter);
        Assert.Equal(projects, string.Join(' ', _cli.Module.Requests.Select(r => Path.GetFileName(r.OutputDirectory))));

        _cli.Module.Requests.Clear();
        _cli.Write("mutate.json", $$"""{ "projectFilter": ["{{filter}}"] }""");
        await RunAsync("--no-test");
        Assert.Equal(projects, string.Join(' ', _cli.Module.Requests.Select(r => Path.GetFileName(r.OutputDirectory))));

        _cli.Module.Requests.Clear();
        await RunAsync("--no-test", "--project-filter", "*");
        Assert.Equal(2, _cli.Module.Requests.Count);
    }

    [Fact]
    public async Task Nothing_to_mutate_is_a_usage_error()
    {
        Assert.Equal((2, "", "No project in Shop.slnx to mutate. Check --project-filter.\n"), await RunAsync("--no-test", "--project-filter", "None"));

        Solution("src/Shop/Shop.csproj", "src/Bills/Bills.csproj");
        Assert.Equal(
            (2, "Shop: no test project references it; skipped.\nBills: no test project references it; skipped.\n",
                "No project in Shop.slnx has a test project that references it. Check --project-filter, or pass --no-test to only build mutants.\n"),
            await RunAsync());
    }

    [Fact]
    public async Task A_solution_that_cannot_be_found_or_read_is_a_usage_error()
    {
        Assert.Equal((2, "", "Solution not found: ~/None.slnx\n"), await _cli.RunAsync("--solution", "None.slnx"));

        _cli.Write("Shop.slnx", "<Solution>");
        (int exit, _, string error) = await RunAsync();
        Assert.Equal(2, exit);
        Assert.StartsWith("Shop.slnx: ", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_options_are_checked_as_for_a_project()
    {
        Assert.Equal((2, "", "--max-mutants (\"maxMutants\") must be at least 1.\n"), await RunAsync("--max-mutants", "0"));
        Assert.Equal((2, "", "Unknown IL mutation mode 'some'. Use off, generated or all.\n"), await RunAsync("--il", "Some"));

        _cli.Write("components/core", "Add {0}.");
        Assert.Equal((1, "", "This install of mutate.net has no C# support (component 'csharp'). Add csharp.\n"), await RunAsync());
    }

    [Fact]
    public async Task Test_projects_and_frameworks_that_are_not_there_are_usage_errors()
    {
        (await RunAsync("--test-project", "none/**")).ShouldBe((2, "", "No test project matches 'none/**'.\n"));

        _cli.Host = _cli.Host with { TestFrameworks = (_, _, _) => Task.FromResult(new TestProjectFrameworks(["net11.0"], ["net11.0"], ["net11.0"])) };
        (await RunAsync("--framework", "net8.0")).ShouldBe((2, "", "--framework net8.0: no test project targets it (Bills.Tests targets net11.0; Shop.Tests targets net11.0).\n"));
        _cli.Module.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task Run_settings_that_cannot_be_used_cost_only_the_projects_they_are_for()
    {
        _cli.NamedRunSettings["Bills.Tests"] = new ProjectRunSettings(null, _cli.PathOf("gone.runsettings"));
        // Its tests could run for Shop too.
        _cli.Write("tests/Bills.Tests/bin/Shop.dll");

        (int exit, _, string error) = await RunAsync();

        Assert.Multiple(
            () => exit.ShouldBe(1),
            () => error.ShouldStartWith("Bills.Tests.csproj names a .runsettings file that cannot be used. The .runsettings file ~/gone.runsettings does not exist.", Case.Sensitive),
            () => Path.GetFileNameWithoutExtension(_cli.Module.Requests.ShouldHaveSingleItem().ProjectPath).ShouldBe("Shop"),
            () => Path.GetFileName(_cli.RunnerOptions.ShouldHaveSingleItem().TestApplicationPath).ShouldBe("Shop.Tests.dll"));
    }

    [Fact]
    public async Task FSharp_projects_are_left_out_when_FSharp_is_not_installed()
    {
        _cli.Write("components/core", "Add {0}.");
        _cli.Write("components/csharp");
        _cli.Write("src/Tax/Tax.fsproj", "<Project />");
        Solution("src/Shop/Shop.csproj", "src/Tax/Tax.fsproj");

        (int exit, string output, _) = await RunAsync("--no-test");

        Assert.Multiple(
            () => exit.ShouldBe(0),
            () => output.ShouldContain("skipped Tax.fsproj: This install of mutate.net has no F# support (component 'fsharp'). Add fsharp.\n", Case.Sensitive),
            () => Path.GetFileNameWithoutExtension(_cli.Module.Requests.ShouldHaveSingleItem().ProjectPath).ShouldBe("Shop"));
    }

    [Fact]
    public async Task Test_projects_come_from_the_command_line_the_config_or_the_solution()
    {
        await RunAsync("--test-project", "tests/Shop.Tests/Shop.Tests.csproj");
        Assert.Equal([_cli.PathOf("tests", "Shop.Tests", "Shop.Tests.csproj")], _targetPaths.Select(p => p.Project));
        Assert.Equal(["Shop"], _cli.Module.Requests.Select(r => Path.GetFileName(r.OutputDirectory)));

        _targetPaths.Clear();
        _cli.Write("config/mutate.json", """{ "solution": "../Shop.slnx", "testProjects": ["../tests/Bills.Tests/Bills.Tests.csproj"] }""");
        await _cli.RunAsync("--config", "config/mutate.json", "--reporter", "json", "--property", "A=b");
        Assert.Equal([_cli.PathOf("tests", "Bills.Tests", "Bills.Tests.csproj")], _targetPaths.Select(p => p.Project));
        Assert.Equal("b", _targetPaths[0].Properties["A"]);
        Assert.Equal("b", _solutionBuilds[^1].Properties["A"]);
    }

    [Fact]
    public async Task Gives_each_runner_the_assemblies_its_output_holds()
    {
        Tests("All.Tests", "Shop", "Bills");
        Tests("Empty.Tests", "Shop");
        File.Delete(_cli.PathOf("tests", "Empty.Tests", "bin", "Shop.dll"));
        Solution("src/Bills/Bills.csproj", "src/Shop/Shop.csproj", "tests/All.Tests/All.Tests.csproj", "tests/Empty.Tests/Empty.Tests.csproj", "tests/Shop.Tests/Shop.Tests.csproj");
        Runner("All.Tests", "All.Sells", [1, 2, 3, 4], killed: [1, 3]);
        _runners["Shop.Tests"].Verdict = (_, _) => new MutantRunResult(MutantStatus.Survived, null, TimeSpan.FromMilliseconds(3));
        _cli.Write(".mutate/work/old/file");

        (int exit, string output, _) = await RunAsync("--keep-work", "--test-filter", "Name~e", "--property-seed", "7", "--timeout-factor", "3", "--timeout-ms", "7000");

        Assert.Equal(0, exit);
        Assert.Contains("testing 4 mutants of 2 project(s) with 2 test project(s), 1 host(s) at once", output, StringComparison.Ordinal);
        Assert.False(Directory.Exists(_cli.PathOf(".mutate", "work", "old")));
        MtpTestRunnerOptions[] options = [.. _cli.RunnerOptions];
        string bills = _cli.PathOf(".mutate", "projects", "Bills", "Bills.dll");
        string shop = _cli.PathOf(".mutate", "projects", "Shop", "Shop.dll");
        Assert.Equal(["All.Tests.dll", "Shop.Tests.dll"], options.Select(o => Path.GetFileName(o.TestApplicationPath)));
        Assert.Equal([bills, shop], options[0].MutatedAssemblyPaths);
        Assert.Equal([shop], options[1].MutatedAssemblyPaths);
        Assert.Equal([_cli.PathOf(".mutate", "work", "0"), _cli.PathOf(".mutate", "work", "1")], options.Select(o => o.WorkingDirectory));
        Assert.All(options, o =>
        {
            Assert.Equal((4, 1, null, true, "Name~e", 7, false), (o.MutantCount, o.Concurrency, o.MaxConcurrency, o.KeepWorkingDirectory, o.TestFilter?.Expression, o.PropertySeed, o.HitCountsVary));
            Assert.Null(o.LeaveOut);
            Assert.NotNull(o.Timings);
        });
        // 10 ms per test, times 3, and 7 seconds; mutants 3 and 4 have a test in each project.
        Assert.Equal(
            [(1, 7030.0), (2, 7030.0), (3, 7060.0), (4, 7060.0)],
            _runners["All.Tests"].Runs.Select(r => (r.Mutant, r.Timeout.TotalMilliseconds)).Order());
        Assert.Equal([4], _runners["Shop.Tests"].Runs.Select(r => r.Mutant).Except([3]));
    }

    [Fact]
    public async Task Runners_report_their_tests_and_random_inputs()
    {
        _runners["Bills.Tests"].Coverage = () =>
        {
            MtpTestRunnerOptions options = _cli.RunnerOptions.First();
            options.PropertyInputsFixed!(new PropertyTestInputsResult(["CsCheck"], ["FsCheck"]));
            options.CoverageProgress!(new CoverageProgress("Bills.Tests", 0, 5, 9));
            return new CoverageResult([Test("Bills.Adds", 1, 2)], []);
        };

        (_, string output, _) = await RunAsync("--test-filter", "Name~e", "--property-seed", "7", "--verbose");

        Assert.Contains("""
            [#]   Bills.Tests: CsCheck inputs come from seed 7, the same in every run
            [#] note: this version of FsCheck in Bills.Tests is not known, so its tests use random inputs and verdicts may differ between runs.
            [#]   Bills.Tests: --test-filter selected 5 of 9 tests; coverage pass
            """.ReplaceLineEndings("\n"), output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_static_mutant_runs_only_the_test_projects_that_load_its_project()
    {
        _runners["Bills.Tests"].Coverage = () => new CoverageResult([Test("Bills.Adds")], [1, 2]);
        _runners["Shop.Tests"].Coverage = () => new CoverageResult([Test("Shop.Compares", 3, 4)], []);

        (_, string output, _) = await RunAsync();

        Assert.Equal([1, 2], _runners["Bills.Tests"].Runs.Select(r => r.Mutant).Order());
        Assert.Equal([3, 4], _runners["Shop.Tests"].Runs.Select(r => r.Mutant).Order());
        Assert.Contains("reused from earlier runs\nStatic    2 ", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task When_the_solution_does_not_build_its_test_projects_build_one_by_one()
    {
        _solutionBuild = (1, "\n  Bills.cs: error CS1002\n");
        _cli.TestBuildFailures["Bills.Tests"] = "Building Bills.Tests.csproj failed.";
        Runner("Shop.Tests", "Shop.Compares", [1, 2], killed: [1, 2]);

        (int exit, string output, string error) = await RunAsync("--verbose", "--break-at", "99");

        Assert.Equal(1, exit);
        Assert.Equal("""
            Building Bills.Tests.csproj failed.
            Bills: Bills was not mutated: none of its test projects can run.
            Bills: Bills.Tests: Building Bills.Tests.csproj failed.
            1 of 2 project(s) failed; the report has the others' results.

            """.ReplaceLineEndings("\n"), error);
        Assert.Contains("""
            [#] Building Shop.slnx failed; building the test projects one by one.
            [#]   Bills.cs: error CS1002
            [#] mutate.net V: building Bills.Tests.csproj
            [#]   dotnet build Bills.Tests.csproj
            """.ReplaceLineEndings("\n"), output, StringComparison.Ordinal);
        Assert.Contains("[#] mutate.net V: building Shop.Tests.csproj\n[#]   dotnet build Shop.Tests.csproj\n", output, StringComparison.Ordinal);
        Assert.Contains("\n  Bills         0 mutants      0 killed      0 stopped      0 survived  score    n/a  FAILED\n", output, StringComparison.Ordinal);
        Assert.Contains("\n  Shop          2 mutants      2 killed      0 stopped      0 survived  score 100.0%\n", output, StringComparison.Ordinal);
        Assert.Empty(_targetPaths);
        MutationReport report = await ReportAsync();
        Assert.Equal(
            [("Bills", _cli.PathOf("src", "Bills", "Bills.csproj"), "csharp", 2), ("Shop", _cli.PathOf("src", "Shop", "Shop.csproj"), "csharp", 0)],
            report.Projects.Select(p => (p.Name, p.Path, p.Language, p.Errors.Count)));
    }

    private async Task<MutationReport> ReportAsync()
    {
        await using FileStream stream = File.OpenRead(_cli.PathOf(".mutate", "mutate-report.json"));
        return (await MutationReport.ReadAsync(stream, TestContext.Current.CancellationToken))!;
    }

    [Fact]
    public async Task A_test_project_whose_output_is_not_found_builds_on_its_own()
    {
        _cli.Host = _cli.Host with { BuiltTargetPath = (project, _, _) => Task.FromResult(project.Contains("Shop.Tests", StringComparison.Ordinal) ? null : CliSandbox.ApplicationOf(project)) };

        (int exit, string output, _) = await RunAsync("--property", "A=b");

        Assert.Equal(0, exit);
        Assert.Contains("building Shop.slnx\nmutate.net V: building Shop.Tests.csproj\nmutate.net V: loading Bills.csproj", output, StringComparison.Ordinal);
        (string project, IReadOnlyDictionary<string, string> properties) = Assert.Single(_cli.BuiltTests);
        Assert.Equal((_cli.PathOf("tests", "Shop.Tests", "Shop.Tests.csproj"), "b"), (project, properties["A"]));
        Assert.Equal(2, _cli.RunnerOptions.Count);
    }

    [Fact]
    public async Task A_test_platform_that_is_not_installed_costs_the_projects_it_tests()
    {
        _cli.Write("components/core", "Add {0}.");
        _cli.Write("components/csharp");

        (int exit, _, string error) = await RunAsync();

        const string Missing = "This install of mutate.net has no Microsoft.Testing.Platform support (component 'dotnet-runner-mtp'). Add dotnet-runner-mtp.";
        Assert.Equal(1, exit);
        Assert.Equal($"""
            Bills.Tests.dll: {Missing}
            Shop.Tests.dll: {Missing}
            Bills: Bills was not mutated: none of its test projects can run.
            Bills: Bills.Tests: Bills.Tests.dll: {Missing}
            Shop: Shop was not mutated: none of its test projects can run.
            Shop: Shop.Tests: Shop.Tests.dll: {Missing}
            2 of 2 project(s) failed; the report has the others' results.

            """.ReplaceLineEndings("\n"), error);
        Assert.Empty(_cli.Module.Requests);
    }

    [Fact]
    public async Task Projects_that_do_not_load_or_compile_fail_and_the_others_run()
    {
        _cli.Module.Build = request => request.ProjectPath.EndsWith("Bills.csproj", StringComparison.Ordinal)
            ? throw new InvalidOperationException("no SDK")
            : new MutationBuildResult
            {
                ProjectName = "Shop",
                ProjectPath = request.ProjectPath,
                Language = "csharp",
                Mutants = [Mutant(request.FirstMutantId)],
                EquivalentMutants = [new EquivalentMutant("Shop.cs", 7, "a.b", "equivalent.identity", "x", "y")],
                Errors = [.. Enumerable.Range(1, 22).Select(i => $"error {i}")],
                Timings = Timings(("load", 5)),
            };

        (int exit, string output, string error) = await RunAsync();

        Assert.Equal(1, exit);
        Assert.Equal(
            ["Bills: Bills could not be loaded: no SDK", .. Enumerable.Range(1, 20).Select(i => $"Shop: error {i}"), "2 of 2 project(s) failed; the report has the others' results.", ""],
            error.Split('\n'));
        using (JsonDocument report = JsonDocument.Parse(_cli.Read(".mutate/mutate-report.json")))
        {
            Assert.Equal("Bills could not be loaded: no SDK", report.RootElement.GetProperty("projects")[0].GetProperty("errors")[0].GetString());
        }

        // No assembly came out, so no mutant was placed.
        Assert.Contains("""
              Bills         0 mutants      0 killed      0 stopped      0 survived  score    n/a  FAILED
              Shop          0 mutants      0 killed      0 stopped      0 survived  score    n/a  FAILED
            Mutants   0 placed (not counted: 0 compile errors, 0 ignored)

            Timings:
              Shop
                load                5 ms
              total               0 ms
            """.ReplaceLineEndings("\n"), output, StringComparison.Ordinal);
        Assert.Empty(_cli.RunnerOptions);
    }

    [Theory]
    [MemberData(nameof(CoverageFailures))]
    public async Task A_test_project_that_cannot_run_costs_only_the_projects_it_tests(Exception failure)
    {
        _runners["Bills.Tests"].Coverage = () => throw failure;

        (int exit, string output, string error) = await RunAsync();

        Assert.Equal((1, $"Bills: Bills.Tests: {failure.Message}\n1 of 2 project(s) failed; the report has the others' results.\n"), (exit, error));
        Assert.Contains("  Shop          2 mutants      2 killed      0 stopped      0 survived  score 100.0%\n", output, StringComparison.Ordinal);
        Assert.Empty(_runners["Bills.Tests"].Runs);
    }

    public static TheoryData<Exception> CoverageFailures() => [new HostFailedException("host"), new HostTimeoutException(TimeSpan.FromSeconds(1)), new InvalidOperationException("invalid"), new IOException("io")];

    [Fact]
    public async Task Tests_that_fail_without_a_mutant_are_named()
    {
        _runners["Bills.Tests"].Coverage = () => new CoverageResult([Test("Bills.Adds", 1, 2), Test("Bills.Fails") with { Passed = false, FailureMessage = "expected 5" }], []);

        (_, _, string error) = await RunAsync();

        Assert.Equal(
            "Bills: Bills.Tests: Tests fail without any mutant active: Bills.Fails. Fix the failing tests first: a mutant can only be judged against a passing test suite.\n"
            + "Bills.Fails:\n    expected 5\n"
            + "1 of 2 project(s) failed; the report has the others' results.\n",
            error);
    }

    [Fact]
    public async Task A_test_host_that_fails_on_a_mutant_ends_the_run()
    {
        _runners["Shop.Tests"].Verdict = (_, _) => throw new HostFailedException("The test host died.");

        (int exit, string output, string error) = await RunAsync();

        Assert.Equal((1, "The test host died.\n"), (exit, error));
        Assert.DoesNotContain("Solution  ", output, StringComparison.Ordinal);
        Assert.False(File.Exists(_cli.PathOf(".mutate", "mutate-report.json")));
    }

    [Fact]
    public async Task A_filter_that_matches_no_test_is_a_usage_error()
    {
        foreach (FakeRunner runner in _runners.Values)
        {
            runner.Coverage = () => new CoverageResult([], []) { Discovered = 3 };
        }

        (int exit, _, string error) = await RunAsync("--test-filter", "Name=None");

        Assert.Equal((2, "--test-filter \"Name=None\" matches none of the 6 tests found. Check the names with 'dotnet test --list-tests', or loosen the filter.\n"), (exit, error));
    }

    [Fact]
    public async Task Verdicts_are_reused_unless_told_otherwise()
    {
        await RunAsync();
        Assert.True(File.Exists(_cli.PathOf(".mutate", "mutate-cache.json")));

        Assert.Contains("Tests     2, 0 mutants tested, 4 reused from earlier runs\n", (await RunAsync()).Output, StringComparison.Ordinal);

        string forced = (await RunAsync("--force")).Output;
        Assert.Contains("placing mutants\n--force: testing every mutant; earlier results are not reused\nmutate.net V: testing", forced, StringComparison.Ordinal);
        Assert.Contains("Tests     2, 4 mutants tested, 0 reused", forced, StringComparison.Ordinal);

        File.Delete(_cli.PathOf(".mutate", "mutate-cache.json"));
        Assert.Contains("Tests     2, 4 mutants tested, 0 reused", (await RunAsync("--no-result-cache")).Output, StringComparison.Ordinal);
        Assert.False(File.Exists(_cli.PathOf(".mutate", "mutate-cache.json")));
    }

    [Fact]
    public async Task The_incremental_file_starts_from_the_cache_and_is_then_read()
    {
        await RunAsync();

        string first = (await RunAsync("--incremental")).Output;
        Assert.Contains("placing mutants\nIncremental file: mutate-incremental.json not found; it is written at the end\nmutate.net V: testing", first, StringComparison.Ordinal);
        Assert.Contains("\nIncremental file: wrote mutate-incremental.json: 4 verdicts reused, 0 tested\nSolution  ", first, StringComparison.Ordinal);

        File.Delete(_cli.PathOf(".mutate", "mutate-cache.json"));
        string second = (await RunAsync("--incremental")).Output;
        Assert.Contains("placing mutants\nIncremental file: mutate-incremental.json has 4 verdicts\n", second, StringComparison.Ordinal);
        Assert.Contains("wrote mutate-incremental.json: 4 verdicts reused, 0 tested\n", second, StringComparison.Ordinal);

        Assert.Contains("wrote mutate-incremental.json: 0 verdicts reused, 4 tested\n", (await RunAsync("--incremental", "--force")).Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_dashboard_sees_the_whole_solution_live()
    {
        var dashboard = new FakeDashboard();
        _cli.Host = _cli.Host with { LiveConnection = dashboard.Connect, Http = () => new HttpClient(new NoNetwork()) };
        _cli.Variables[DashboardReporter.ApiKeyVariable] = "key";

        (int exit, string output, _) = await RunAsync("--timings", "--dashboard-live", "--dashboard-url", "https://d", "--dashboard-project", "p", "--dashboard-version", "v");

        LiveRunUpdate last = dashboard.Sent.OfType<LiveRunUpdate>().Last();
        Assert.Multiple(
            () => exit.ShouldBe(0),
            () => output[output.IndexOf("Phase timings", StringComparison.Ordinal)..].ShouldContain("build tests", Case.Sensitive),
            () => (last.Done, last.ToTest, last.Counts.Killed, last.Counts.Survived).ShouldBe((4, 4, 3, 1)),
            () => dashboard.Sent.OfType<LiveRunUpdate>().SelectMany(u => u.Results).Select(r => r.Id).Order().ShouldBe([1, 2, 3, 4]));
    }

    [Fact]
    public async Task Since_leaves_out_what_did_not_change()
    {
        (int exit, _, string error) = await RunAsync("--since", "main");
        Assert.Equal(2, exit);
        Assert.StartsWith("--since main: git rev-parse --show-toplevel failed: ", error, StringComparison.Ordinal);

        _cli.Write("src/Shop/Shop.cs", "class Shop;");
        string billsTest = _cli.Write("tests/Bills.Tests/BillsTests.cs", "class BillsTests;");
        _cli.Write("src/Bills/Bills.cs", "class Bills;");
        GitRepository.Commit(_cli.Root);
        _cli.Write("src/Shop/Shop.cs", "class Shop { }");
        Assert.Contains("Tests     2, 2 mutants tested, 0 reused from earlier runs, 2 unchanged and skipped\n", (await RunAsync("--since", "HEAD", "--no-result-cache")).Output, StringComparison.Ordinal);
        Assert.Empty(_runners["Bills.Tests"].Runs);
        Mutant skipped = (await ReportAsync()).Projects.Single(p => p.Name == "Bills").Files[0].Mutants[0];
        Assert.Equal((MutantStatus.Ignored, "Not changed since HEAD, and no earlier result applies."), (skipped.Status, skipped.StatusReason));

        // The config may name the ref.
        _cli.Write("mutate.json", """{ "since": "HEAD" }""");
        Assert.Contains(", 2 unchanged and skipped\n", (await RunAsync("--no-result-cache")).Output, StringComparison.Ordinal);

        // A changed test brings back what it covers.
        _cli.Write("tests/Bills.Tests/BillsTests.cs", "class BillsTests { }");
        _runners["Bills.Tests"].Coverage = () => new CoverageResult([Test("Bills.Adds", 1, 2) with { SourceFile = billsTest }], []);
        Assert.Contains("Tests     2, 4 mutants tested, 0 reused from earlier runs\n", (await RunAsync("--no-result-cache")).Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Architecture_tests_run_apart_from_the_others()
    {
        var architecture = new List<ArchitectureTestRunnerOptions>();
        _cli.Host = _cli.Host with
        {
            ArchitectureRunner = o =>
            {
                architecture.Add(o);
                return new FakeRunner { Coverage = () => new CoverageResult([Test("Rules.Layers", 2)], []) };
            },
        };
        _cli.Module.Build = request => new MutationBuildResult
        {
            ProjectName = Path.GetFileNameWithoutExtension(request.ProjectPath),
            ProjectPath = request.ProjectPath,
            Language = "csharp",
            Mutants = [Mutant(request.FirstMutantId), Mutant(request.FirstMutantId + 1, mutator: "arch.unseal", origin: "architecture")],
            ArtifactPath = Path.Combine(request.OutputDirectory, Path.GetFileNameWithoutExtension(request.ProjectPath) + ".dll"),
            Variants = new FakeVariants(),
            Timings = Timings(),
        };

        (_, string output, _) = await RunAsync("--architecture-tests", "Name~Layers");

        Assert.Contains("placing mutants\nArchitecture tests in Bills.Tests, Shop.Tests: run on their own against 2 arch.* mutants\n", output, StringComparison.Ordinal);
        Assert.Equal([CliSandbox.ApplicationOf(_cli.PathOf("tests", "Bills.Tests", "Bills.Tests.csproj"))], _cli.Module.Requests[0].ArchitectureTestApplications);
        Assert.Equal([CliSandbox.ApplicationOf(_cli.PathOf("tests", "Shop.Tests", "Shop.Tests.csproj"))], _cli.Module.Requests[1].ArchitectureTestApplications);
        Assert.Equal([_cli.PathOf(".mutate", "work", "1"), _cli.PathOf(".mutate", "work", "3")], architecture.Select(a => a.WorkingDirectory));
        Assert.All(architecture, a => Assert.Equal((2, false), (a.Variants.Count, a.KeepWorkingDirectory)));
        await RunAsync("--architecture-tests", "Name~Layers", "--keep-work");
        Assert.True(architecture[^1].KeepWorkingDirectory);
        Assert.All(_cli.RunnerOptions, o => Assert.NotNull(o.LeaveOut));
        Assert.Contains("with 2 test project(s)", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Property_tests_add_their_mutators_to_the_projects_they_test()
    {
        _cli.Write("tests/Bills.Tests/Bills.Tests.csproj", """<Project><ItemGroup><ProjectReference Include="../../src/Bills/Bills.csproj" /><PackageReference Include="CsCheck" /></ItemGroup></Project>""");
        _cli.Write("tests/Bills.Tests/Laws.cs", "class Laws { void Runs() => Gen.Int.SampleParallel(Add); }");

        (_, string output, _) = await RunAsync();

        Assert.Contains("CsCheck tests found: added the property.* mutators for ", output, StringComparison.Ordinal);
        Assert.NotEmpty(_cli.Module.Requests[0].Filter.IncludeMutators);
        Assert.Empty(_cli.Module.Requests[1].Filter.IncludeMutators);
        // Tests with threads of their own get 30 seconds, in every test project of the run.
        Assert.All(_cli.RunnerOptions, o => Assert.True(o.HitCountsVary));
        Assert.All(_runners.Values.SelectMany(r => r.Runs), r => Assert.True(r.Timeout >= TimeSpan.FromSeconds(30)));
    }

    [Fact]
    public async Task Exit_codes_follow_the_score_the_survivors_and_the_budget()
    {
        Assert.Equal((3, "Mutation score 75.00% is below the break threshold of 76%. Exiting with code 3.\n"), await ExitAsync("--break-at", "76"));
        Assert.Equal((5, "1 mutant(s) survived and --fail-on-survivors is set. Exiting with code 5.\n"), await ExitAsync("--fail-on-survivors"));

        (int exit, string output, string error) = await RunAsync("--max-mutants", "2", "--force");
        Assert.Equal(4, exit);
        Assert.StartsWith("The run is incomplete (", error, StringComparison.Ordinal);
        Assert.Contains("reused from earlier runs\nINCOMPLETE ", output, StringComparison.Ordinal);

        async Task<(int, string)> ExitAsync(params string[] args)
        {
            (int code, _, string message) = await RunAsync(args);
            return (code, message);
        }
    }

    [Fact]
    public async Task Json_names_the_solution_and_the_thresholds()
    {
        (_, string output, _) = await RunAsync("--format", "json", "--break-at", "10");

        System.Text.Json.JsonElement json = System.Text.Json.JsonElement.Parse(output);
        Assert.Equal(("solution", "~/Shop.slnx", "warning", 4, 1), (json.GetProperty("kind").GetString(), json.GetProperty("target").GetString(), json.GetProperty("thresholds").GetProperty("level").GetString(), json.GetProperty("counts").GetProperty("total").GetInt32(), json.GetProperty("survivors").GetArrayLength()));
        Assert.Equal(10, json.GetProperty("thresholds").GetProperty("break").GetInt32());
        Assert.Equal((4, "~/.mutate/mutate-report.json"), (json.GetProperty("tested").GetInt32(), json.GetProperty("reports")[0].GetString()));
    }

    [Fact]
    public async Task Confirmed_kills_have_a_line()
    {
        (_, string output, _) = await RunAsync("--confirm-kills");

        Assert.Matches(@"reused from earlier runs\nConfirmed 3 kills confirmed on the original code in \d+\.\d s; no killing test failed without its mutant\.\n\nSurvived:\n", output);
    }

    [Fact]
    public async Task Timings_and_annotations_follow_the_summary()
    {
        _cli.Write("mutate.json", """{ "timings": true }""");
        _cli.Variables["GITHUB_ACTIONS"] = "true";
        _cli.Variables["GITHUB_STEP_SUMMARY"] = _cli.PathOf("summary.md");

        (_, string output, _) = await RunAsync("--reporter", "github");
        Assert.Matches(@"mutate-report\.json\nReport            ~/summary\.md\nPhase timings \(wall clock\):\n  build tests ", output);
        Assert.Contains("\n  Bills:load                    120 ms\n", output, StringComparison.Ordinal);
        Assert.Contains("\n::warning file=src/Bills/Bills.cs,line=4,", output, StringComparison.Ordinal);
        Assert.True(File.Exists(_cli.PathOf("summary.md")));

        File.Delete(_cli.PathOf("mutate.json"));
        Assert.Contains("Phase timings (wall clock):", (await RunAsync("--timings")).Output, StringComparison.Ordinal);
        output = (await RunAsync()).Output;
        Assert.DoesNotContain("Phase timings", output, StringComparison.Ordinal);
        Assert.DoesNotContain("::warning", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Reports_show_generated_code_from_the_build()
    {
        _cli.Module.Build = request =>
        {
            MutationBuildResult built = Result(request, "csharp", Two(request));
            return new MutationBuildResult
            {
                ProjectName = built.ProjectName,
                ProjectPath = built.ProjectPath,
                Language = built.Language,
                Mutants = built.Mutants,
                ArtifactPath = built.ArtifactPath,
                Timings = built.Timings,
                SourceTexts = new Dictionary<string, string> { [built.Mutants[0].FilePath] = $"// generated for {built.ProjectName}\n\nif (a < b)\n" },
            };
        };
        _cli.Write("src/Shop/Shop.cs", "// on disk");

        await RunAsync("--reporter", "stryker");

        string report = _cli.Read(".mutate/" + StrykerReport.FileName);
        Assert.Contains("generated for Bills", report, StringComparison.Ordinal);
        Assert.Contains("generated for Shop", report, StringComparison.Ordinal);
        Assert.DoesNotContain("on disk", report, StringComparison.Ordinal);

        _cli.Module.Build = request => Result(request, "csharp", Two(request));
        await RunAsync("--reporter", "stryker");
        Assert.Contains("on disk", _cli.Read(".mutate/" + StrykerReport.FileName), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Says_when_idle_cores_raised_the_number_of_hosts()
    {
        _runners["Bills.Tests"].Coverage = () => new CoverageResult([Test("Bills.Adds", 1, 2)], []) { HostCpuUtilization = 0.1 };
        _runners["Shop.Tests"].Coverage = () => new CoverageResult([Test("Shop.Compares", 3, 4)], []) { HostCpuUtilization = 0.1 };

        (_, string output, _) = await _cli.RunAsync("--solution", "Shop.slnx", "--reporter", "json");

        Assert.Matches(@"at once\n  the hosts kept \d+% of the cores busy in the coverage pass: running \d+ at once instead of \d+ \(--concurrency fixes the number\)\n  \d/4 tested\n", output);
    }

    [Fact]
    public async Task Without_a_number_of_hosts_there_is_one_per_core()
    {
        await _cli.RunAsync("--solution", "Shop.slnx", "--reporter", "json");

        Assert.All(_cli.RunnerOptions, o => Assert.Equal((8, 24), (o.Concurrency, o.MaxConcurrency)));
    }

    [Fact]
    public async Task The_config_chooses_the_il_mode_and_is_named_when_verbose()
    {
        _cli.Write("mutate.json", """{ "ilMutation": "generated" }""");

        (_, string output, _) = await RunAsync("--verbose", "--no-test");

        Assert.Equal(IlMutationMode.Generated, Assert.Single(_cli.ModuleOptions).IlMutation);
        Assert.Contains("  config: ~/mutate.json\n", output, StringComparison.Ordinal);
        Assert.Contains("  project: ~/src/Shop/Shop.csproj\n", output, StringComparison.Ordinal);
        Assert.DoesNotContain("(tests: ", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Verbose_lists_every_test_project_and_what_it_tests()
    {
        Tests("Shop.Tests", "Shop", "Bills");

        (_, string output, _) = await RunAsync("--verbose");

        Assert.Contains("  project: ~/src/Bills/Bills.csproj (tests: Bills.Tests, Shop.Tests)\n", output, StringComparison.Ordinal);
        Assert.Contains("  test project: ~/tests/Shop.Tests/Shop.Tests.csproj (Bills, Shop)\n", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Builds_are_logged_only_when_verbose()
    {
        var logs = new List<bool>();
        _cli.Host = _cli.Host with
        {
            BuildSolution = (_, _, _, log) =>
            {
                logs.Add(log is not null);
                return Task.FromResult((1, "broken"));
            },
            BuildTests = (project, _, _, log) =>
            {
                logs.Add(log is not null);
                return Task.FromResult(CliSandbox.ApplicationOf(project));
            },
        };

        await RunAsync();
        await RunAsync("--verbose");

        Assert.Equal([false, false, false, true, true, true], logs);
    }

    [Fact]
    public async Task A_project_with_one_working_test_project_is_still_tested()
    {
        Tests("Shop.Tests", "Shop", "Bills");
        _solutionBuild = (1, "broken");
        _cli.TestBuildFailures["Bills.Tests"] = "no such type";
        Runner("Shop.Tests", "Shop.Compares", [1, 2, 3, 4], killed: [1, 2, 3, 4]);

        (int exit, string output, string error) = await RunAsync();

        Assert.Equal(1, exit);
        Assert.Contains("Mutants   4: Killed 100.0% (4)", output, StringComparison.Ordinal);
        Assert.DoesNotContain("Survived:", output, StringComparison.Ordinal);
        Assert.Contains("Bills: Bills.Tests: no such type\n1 of 2 project(s) failed", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Property_mutators_are_only_for_runs_with_tests()
    {
        _cli.Write("tests/Bills.Tests/Bills.Tests.csproj", """<Project><ItemGroup><ProjectReference Include="../../src/Bills/Bills.csproj" /><PackageReference Include="CsCheck" /></ItemGroup></Project>""");
        _cli.Write("tests/Bills.Tests/Laws.cs", "class Laws { void Runs() => Gen.Int.Sample(Add); }");

        Assert.DoesNotContain("property.*", (await RunAsync("--no-test")).Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_project_without_mutants_costs_the_others_nothing()
    {
        _cli.Module.Build = request => Result(request, "csharp", request.ProjectPath.EndsWith("Bills.csproj", StringComparison.Ordinal) ? [] : Two(request));
        Runner("Shop.Tests", "Shop.Compares", [1, 2], killed: [1, 2]);

        (int exit, string output, string error) = await RunAsync();

        Assert.Equal((0, ""), (exit, error));
        Assert.Contains("Mutants   2: Killed 100.0% (2)", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Mutants_without_a_verdict_are_tested_beside_those_that_did_not_compile()
    {
        _cli.Module.Build = request => Result(request, "csharp", Mutant(request.FirstMutantId, MutantStatus.CompileError), Mutant(request.FirstMutantId + 1));

        await RunAsync();

        Assert.Equal([2], _runners["Bills.Tests"].Runs.Select(r => r.Mutant));
        Assert.Equal([4], _runners["Shop.Tests"].Runs.Select(r => r.Mutant));
    }

    [Fact]
    public async Task The_report_has_when_the_run_started_and_ended()
    {
        _cli.Time.Step = TimeSpan.FromSeconds(1);

        await RunAsync();

        System.Text.Json.JsonElement report = System.Text.Json.JsonElement.Parse(_cli.Read(".mutate/mutate-report.json"));
        Assert.True(report.GetProperty("startedAt").GetDateTimeOffset() < report.GetProperty("endedAt").GetDateTimeOffset());
    }

    [Fact]
    public async Task A_test_platform_that_is_left_out_stops_only_the_projects_that_use_it()
    {
        Tests("Bills.Tests", "Bills", "Shop");
        // With VSTest's host beside it and no entry point, an assembly runs on VSTest.
        TestAssembly.Write(_cli.PathOf("tests", "Shop.Tests", "bin"), "Shop.Tests", []);
        _cli.Write("tests/Shop.Tests/bin/testhost.dll");
        _cli.Write("components/core");
        _cli.Write("components/csharp");
        _cli.Write("components/dotnet-runner-mtp");

        (int exit, _, string error) = await RunAsync();

        Assert.Equal(1, exit);
        Assert.StartsWith("Shop.Tests.dll: This install of mutate.net has no VSTest support", error, StringComparison.Ordinal);
        Assert.Equal(CliSandbox.ApplicationOf(_cli.PathOf("tests", "Bills.Tests", "Bills.Tests.csproj")), Assert.Single(_cli.RunnerOptions).TestApplicationPath);
    }

    [Fact]
    public async Task Test_output_without_the_mutated_assemblies_runs_no_tests()
    {
        File.Delete(_cli.PathOf("tests", "Bills.Tests", "bin", "Bills.dll"));
        File.Delete(_cli.PathOf("tests", "Shop.Tests", "bin", "Shop.dll"));

        (int exit, string output, _) = await RunAsync();

        Assert.Equal(0, exit);
        Assert.Contains("placing mutants\nSolution  Shop.slnx", output, StringComparison.Ordinal);
        Assert.Contains("Mutants   4 placed", output, StringComparison.Ordinal);
        Assert.Empty(_cli.RunnerOptions);
    }

    [Fact]
    public async Task Since_on_the_command_line_wins_and_one_changed_test_of_several_is_enough()
    {
        _cli.Write(".gitignore", ".mutate/\n");
        _cli.Write("mutate.json", """{ "since": "nope" }""");
        GitRepository.Commit(_cli.Root);
        string changed = _cli.Write("tests/Bills.Tests/BillsTests.cs", "class BillsTests { }");
        _runners["Bills.Tests"].Coverage = () => new CoverageResult([Test("A", 1) with { SourceFile = _cli.PathOf("same.cs") }, Test("B", 1) with { SourceFile = changed }], []);

        (int exit, _, string error) = await RunAsync("--since", "HEAD");

        Assert.Equal((0, ""), (exit, error));
        Assert.Equal([1], _runners["Bills.Tests"].Runs.Select(r => r.Mutant));
        Assert.Empty(_runners["Shop.Tests"].Runs);
    }

    [Fact]
    public async Task Progress_shows_every_quarter_of_the_mutants()
    {
        Solution("src/Shop/Shop.csproj", "tests/Shop.Tests/Shop.Tests.csproj");
        int[] ids = [.. Enumerable.Range(1, 16)];
        _cli.Module.Build = request => Result(request, "csharp", [.. ids.Select(i => Mutant(i, line: i))]);
        Runner("Shop.Tests", "Shop.Compares", ids, killed: ids);

        (_, string output, _) = await RunAsync();

        Assert.Equal(["  4/16 tested", "  8/16 tested", "  12/16 tested", "  16/16 tested"], output.Split('\n').Where(l => l.EndsWith(" tested", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task Only_tests_that_were_named_are_reported_as_unused()
    {
        _cli.WriteTestProject("Empty.Tests");
        Solution("src/Bills/Bills.csproj", "src/Shop/Shop.csproj", "tests/Bills.Tests/Bills.Tests.csproj", "tests/Shop.Tests/Shop.Tests.csproj", "tests/Empty.Tests/Empty.Tests.csproj");

        string found = (await RunAsync()).Output;
        string named = (await RunAsync("-t", "tests/*")).Output;
        string untested = (await RunAsync("-t", "tests/*", "--no-test")).Output;

        Assert.Multiple(
            () => found.ShouldNotContain("not run"),
            () => named.Split('\n').Where(l => l.EndsWith("not run.", StringComparison.Ordinal)).ShouldBe(["Empty.Tests references none of the projects to mutate; not run."]),
            () => untested.ShouldNotContain("not run"));
    }

    [Fact]
    public async Task Frameworks_do_not_matter_without_tests()
    {
        _cli.Host = _cli.Host with { TestFrameworks = (_, _, _) => Task.FromResult(new TestProjectFrameworks(["net11.0"], ["net11.0"], ["net11.0"])) };

        (int exit, _, string error) = await RunAsync("--no-test", "--framework", "net8.0");

        (exit, error).ShouldBe((0, ""));
    }

    [Fact]
    public async Task The_framework_of_each_build_is_named()
    {
        _cli.Host = _cli.Host with { TestFrameworks = (_, _, _) => Task.FromResult(new TestProjectFrameworks(["net11.0"], ["net11.0"], ["net11.0"])) };
        _solutionBuild = (1, "broken");
        _cli.Module.Build = request =>
        {
            MutationBuildResult built = Result(request, "csharp", Two(request));
            return new MutationBuildResult { ProjectName = built.ProjectName, ProjectPath = built.ProjectPath, Language = "csharp", Mutants = built.Mutants, ArtifactPath = built.ArtifactPath, Timings = built.Timings, TargetFramework = "net11.0" };
        };

        (_, string output, _) = await RunAsync("--framework", "net11.0", "--verbose");

        Assert.Multiple(
            () => output.ShouldContain("mutate.net V: building Shop.Tests.csproj for net11.0\n", Case.Sensitive),
            () => output.ShouldContain("  test project: ~/tests/Shop.Tests/Shop.Tests.csproj for net11.0 (Shop)\n", Case.Sensitive),
            () => output.ShouldContain("  Shop: mutated for net11.0\n", Case.Sensitive));
    }

    [Fact]
    public async Task Without_a_filter_the_coverage_pass_counts_the_tests()
    {
        _runners["Bills.Tests"].Coverage = () =>
        {
            _cli.RunnerOptions.First().CoverageProgress!(new CoverageProgress("Bills.Tests", 0, 5, 9));
            return new CoverageResult([Test("Bills.Adds", 1, 2)], []);
        };

        (await RunAsync()).Output.ShouldContain("\n  Bills.Tests: 5 tests; coverage pass\n", Case.Sensitive);
    }

    [Fact]
    public async Task One_project_with_browser_tests_gives_all_mutants_longer()
    {
        _cli.Write("tests/Bills.Tests/Bills.Tests.csproj", """<Project><ItemGroup><ProjectReference Include="../../src/Bills/Bills.csproj" /><PackageReference Include="Microsoft.Playwright" /></ItemGroup></Project>""");
        CliApp.RunOptions options = CliApp.ParseRunOptions(CommandLine.Parse([]), new MutateConfig(), _cli.Root, out _)!;

        await RunAsync();

        TimeSpan limit = options.ForRun(false, null, null, null, new RunCompletion(), browserTests: true).TimeoutBase;
        Assert.Multiple(
            () => limit.ShouldBeGreaterThan(options.Scheduler.TimeoutBase),
            () => _runners["Shop.Tests"].Runs.ShouldAllBe(r => r.Timeout > limit));
    }

    [Fact]
    public async Task Projects_that_the_solution_does_not_have_are_named_from_the_first()
    {
        Project("One");
        Project("Two");

        (await RunAsync("--project", "src/One", "--project", "src/Two")).Error.ShouldStartWith("Shop.slnx does not list src/One/One.csproj.", Case.Sensitive);
    }

    [Fact]
    public async Task FSharp_tests_of_CSharp_projects_run_without_FSharp_support()
    {
        _cli.Write("components/core", "Add {0}.");
        _cli.Write("components/csharp");
        _cli.Write("components/dotnet-runner-mtp");
        _cli.Write("tests/Laws.Tests/Laws.Tests.fsproj", """<Project><ItemGroup><ProjectReference Include="../../src/Shop/Shop.csproj" /></ItemGroup></Project>""");
        _cli.Write("tests/Laws.Tests/bin/Laws.Tests.dll");
        _cli.Write("tests/Laws.Tests/bin/Shop.dll");
        Solution("src/Shop/Shop.csproj", "tests/Laws.Tests/Laws.Tests.fsproj");
        Runner("Laws.Tests", "Laws.Hold", [1, 2], killed: [1, 2]);

        (int exit, string output, string error) = await RunAsync();

        Assert.Multiple(
            () => (exit, error).ShouldBe((0, "")),
            () => output.ShouldNotContain("skipped"),
            () => _runners["Laws.Tests"].Runs.Count.ShouldBe(2));
    }

    [Fact]
    public async Task Names_line_up_with_the_longest()
    {
        Project("Shop.Warehouse");
        Tests("Shop.Tests", "Shop", "Shop.Warehouse");
        Solution("src/Shop/Shop.csproj", "src/Shop.Warehouse/Shop.Warehouse.csproj", "tests/Shop.Tests/Shop.Tests.csproj");

        (_, string output, _) = await RunAsync("--no-test");

        Assert.Contains("\n  Shop                2 mutants", output, StringComparison.Ordinal);
        Assert.Contains("\n  Shop.Warehouse      2 mutants", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_test_project_that_fails_offers_no_tests_and_no_static_mutants()
    {
        var failing = new SolutionRun.IsolatedRunner(new TestBuild("A.Tests"), new FakeRunner { Coverage = () => new CoverageResult([Test("t", 1) with { Passed = false }], [1]) });

        CoverageResult coverage = await failing.RunCoveragePassAsync(TestContext.Current.CancellationToken);

        Assert.Empty(coverage.Tests);
        Assert.Empty(coverage.StaticMutantIds);
        Assert.Empty(await failing.FindDoubtfulVerdictsAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task A_solution_uses_the_settings_of_CSharp()
    {
        _cli.Write("mutate.json", """{ "languages": { "csharp": { "mutate": ["a.cs"] }, "fsharp": { "mutate": ["b.fs", "c.fs"] } } }""");

        await RunAsync();

        _cli.Module.Requests.Select(r => string.Join(' ', r.Filter.IncludeFiles)).ShouldBe(["a.cs", "a.cs"]);
    }
}
