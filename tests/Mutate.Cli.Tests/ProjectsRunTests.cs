using System.Text.Json;
using MutateNet.Core;
using MutateNet.Go;
using MutateNet.JavaScript;
using MutateNet.Mtp;
using MutateNet.Testing;
using static MutateNet.Cli.Tests.Fakes;

namespace MutateNet.Cli.Tests;

/// <summary>Runs over a list of projects, with fake builds and tests; <see cref="ProjectsEndToEndTests"/> does them for real.</summary>
public sealed class ProjectsRunTests : IDisposable
{
    private readonly CliSandbox _cli = new();
    private readonly FakeCommand _node = new();
    private readonly List<string> _solutionBuilds = [];
    private readonly FakeRunner _web = new() { Coverage = () => new CoverageResult([Test("web", 1, 2)], []) };

    public ProjectsRunTests()
    {
        _cli.Host = _cli.Host with
        {
            BuildSolution = (solution, _, _, _) =>
            {
                _solutionBuilds.Add(File.ReadAllText(solution));
                return Task.FromResult((0, ""));
            },
            BuiltTargetPath = (project, _, _) => Task.FromResult<string?>(CliSandbox.ApplicationOf(project)),
            Node = _ => new NodeEngine(_node.FilePath, "cli.mjs"),
            JavaScriptRunner = _ => _web,
        };
        _cli.Write("src/Bills/Bills.csproj", "<Project />");
        _cli.Write("src/Shop/Shop.csproj", "<Project />");
        _cli.Write("src/Tax/Tax.fsproj", "<Project />");
        _cli.Write("web/package.json", """{ "name": "shop" }""");
        _node.Answer(new FakeAnswer
        {
            Output = JsonSerializer.Serialize(new
            {
                errors = Array.Empty<string>(),
                mutants = Enumerable.Range(1, 2).Select(id => new
                {
                    id,
                    key = new string('a', 31) + id,
                    mutatorId = "arith.plus-to-minus",
                    description = "+ to -",
                    filePath = "shop.js",
                    location = new { startLine = 1, startColumn = 2, endLine = 3, endColumn = 4, spanStart = 5, spanLength = 6 },
                    originalText = "a + b",
                    replacementText = "a - b",
                    status = "Pending",
                }),
                placed = new Dictionary<string, int[][]>(),
            }),
        });
        _cli.Module.Build = request => Result(request, "csharp", Mutant(request.FirstMutantId), Mutant(request.FirstMutantId + 1, line: 4));
    }

    public void Dispose()
    {
        _node.Dispose();
        _cli.Dispose();
    }

    /// <summary>A test project whose output holds the assemblies of the projects it references, and one test for each mutant.</summary>
    private FakeRunner Tests(string name, int[] covers, int[] killed, params string[] references)
    {
        string text = string.Concat(references.Select(r => $"<ProjectReference Include=\"../../src/{r}/{(r == "Tax" ? "Tax.fsproj" : r + ".csproj")}\" />"));
        _cli.Write($"tests/{name}/{name}.csproj", $"<Project><ItemGroup>{text}</ItemGroup></Project>");
        _cli.Write($"tests/{name}/bin/{name}.dll");
        foreach (string reference in references)
        {
            _cli.Write($"tests/{name}/bin/{reference}.dll");
        }

        var runner = new FakeRunner
        {
            Coverage = () => new CoverageResult([Test(name, covers)], []),
            Verdict = (id, tests) => new MutantRunResult(killed.Contains(id) ? MutantStatus.Killed : MutantStatus.Survived, killed.Contains(id) ? tests[0] : null, TimeSpan.FromMilliseconds(3)),
        };
        _cli.Runners[name] = runner;
        return runner;
    }

    private Task<(int Exit, string Output, string Error)> RunAsync(params string[] args) => _cli.RunAsync(["--concurrency", "1", "--reporter", "json", .. args]);

    private async Task<MutationReport> ReportAsync(string path = ".mutate/mutate-report.json")
    {
        await using FileStream stream = File.OpenRead(_cli.PathOf(path.Split('/')));
        return (await MutationReport.ReadAsync(stream, TestContext.Current.CancellationToken))!;
    }

    [Fact]
    public async Task One_test_project_tests_several_assemblies_in_one_pass()
    {
        Tests("All.Tests", [1, 2, 3, 4], [1, 3, 4], "Bills", "Shop");

        (int exit, string output, string error) = await RunAsync("--project", "src/Bills", "--project", "src/Shop");

        Assert.Equal((0, ""), (exit, error));
        Assert.Contains("""
            Projects  2
              Bills         2 mutants      1 killed      0 stopped      1 survived  score  50.0%
              Shop          2 mutants      2 killed      0 stopped      0 survived  score 100.0%
            """.ReplaceLineEndings("\n"), output, StringComparison.Ordinal);
        MtpTestRunnerOptions options = Assert.Single(_cli.RunnerOptions);
        Assert.Equal(["Bills.dll", "Shop.dll"], options.MutatedAssemblyPaths.Select(p => Path.GetFileName(p)));
        // One test project needs no solution to build.
        Assert.Empty(_solutionBuilds);
        Assert.Single(_cli.BuiltTests);
    }

    [Fact]
    public async Task Several_test_projects_test_one_assembly_and_build_together()
    {
        FakeRunner unit = Tests("Unit.Tests", [1, 3], [1], "Shop", "Bills");
        FakeRunner integration = Tests("Integration.Tests", [1, 2, 3], [2], "Shop");

        (int exit, _, string error) = await RunAsync("--project", "src/Shop", "--project", "src/Bills", "-t", "tests/**");

        Assert.Equal((0, ""), (exit, error));
        string solution = Assert.Single(_solutionBuilds);
        Assert.Contains("Unit.Tests.csproj", solution, StringComparison.Ordinal);
        Assert.Contains("Integration.Tests.csproj", solution, StringComparison.Ordinal);
        MutationReport report = await ReportAsync();
        Mutant[] shop = [.. report.Projects.Single(p => p.Name == "Shop").Files.SelectMany(f => f.Mutants)];
        Assert.Equal([MutantStatus.Killed, MutantStatus.Killed], shop.Select(m => m.Status));
        // Integration.Tests never sees Bills, whose mutant is 3.
        Assert.Equal([1, 3], unit.Runs.Select(r => r.Mutant).Order());
        Assert.DoesNotContain(integration.Runs, r => r.Mutant == 3);
    }

    [Fact]
    public async Task A_test_project_given_as_the_project_mutates_all_it_references_and_runs_alone()
    {
        Tests("Bills.Tests", [1], [1], "Bills");
        Tests("All.Tests", [1, 2, 3, 4], [1, 2, 3, 4], "Bills", "Shop");
        string project = _cli.PathOf("tests", "All.Tests", "All.Tests.csproj");
        File.WriteAllText(project, File.ReadAllText(project).Replace("<Project>", "<Project><PropertyGroup><IsTestProject>true</IsTestProject></PropertyGroup>", StringComparison.Ordinal));

        (int exit, _, string error) = await RunAsync("--project", "tests/All.Tests");

        Assert.Equal((0, ""), (exit, error));
        Assert.Equal(["Bills", "Shop"], (await ReportAsync()).Projects.Select(p => p.Name));
        Assert.Equal(["All.Tests.dll"], _cli.RunnerOptions.Select(o => Path.GetFileName(o.TestApplicationPath)));
    }

    [Fact]
    public async Task CSharp_and_FSharp_run_together_each_with_its_own_files()
    {
        Tests("All.Tests", [1, 2, 3, 4], [1, 2, 3, 4], "Shop", "Tax");
        _cli.Write("mutate.json", """{ "projects": ["src/*", "!Bills"], "mutate": ["**/*.cs"] }""");
        var requests = new List<MutationBuildRequest>();
        Func<MutationBuildRequest, MutationBuildResult> build = _cli.Module.Build;
        _cli.Module.Build = request =>
        {
            requests.Add(request);
            return build(request);
        };

        (int exit, _, string error) = await RunAsync();

        Assert.Equal((0, ""), (exit, error));
        Assert.Equal([("Shop.csproj", 1), ("Tax.fsproj", 3)], requests.Select(r => (Path.GetFileName(r.ProjectPath), r.FirstMutantId)).Order());
        Assert.Equal(["**/*.cs"], requests.Single(r => r.ProjectPath.EndsWith(".csproj", StringComparison.Ordinal)).Filter.IncludeFiles);
        Assert.Empty(requests.Single(r => r.ProjectPath.EndsWith(".fsproj", StringComparison.Ordinal)).Filter.IncludeFiles);
    }

    [Fact]
    public async Task A_test_project_that_references_none_of_them_is_named_and_not_run()
    {
        Tests("All.Tests", [1, 2, 3, 4], [1, 2, 3, 4], "Shop", "Bills");
        Tests("Tax.Tests", [], [], "Tax");

        (_, string output, _) = await RunAsync("--project", "src/Shop", "--project", "src/Bills", "-t", "tests/*");

        Assert.Contains("Tax.Tests references none of the projects to mutate; not run.\n", output, StringComparison.Ordinal);
        Assert.Single(_cli.RunnerOptions);
    }

    [Fact]
    public async Task Projects_given_with_a_solution_are_the_ones_of_it_to_mutate()
    {
        Tests("All.Tests", [1, 2], [1, 2], "Shop", "Bills");
        _cli.Write("Shop.slnx", """<Solution><Project Path="src/Bills/Bills.csproj" /><Project Path="src/Shop/Shop.csproj" /><Project Path="tests/All.Tests/All.Tests.csproj" /></Solution>""");

        (int exit, _, string error) = await RunAsync("--solution", "Shop.slnx", "--project", "src/Shop");
        Assert.Equal((0, ""), (exit, error));
        Assert.Equal(["Shop"], (await ReportAsync()).Projects.Select(p => p.Name));

        Assert.Equal((2, "", "Shop.slnx does not list src/Tax/Tax.fsproj. Leave the solution out to run the projects on their own.\n"), await RunAsync("--solution", "Shop.slnx", "--project", "src/Tax"));
    }

    [Fact]
    public async Task Assemblies_of_one_name_go_to_the_tests_that_reference_them()
    {
        _cli.Write("old/Shop/Shop.csproj", "<Project />");
        Tests("New.Tests", [1, 2], [1, 2], "Shop");
        _cli.Write("tests/Old.Tests/Old.Tests.csproj", """<Project><ItemGroup><ProjectReference Include="../../old/Shop/Shop.csproj" /></ItemGroup></Project>""");
        _cli.Write("tests/Old.Tests/bin/Shop.dll");
        _cli.Runners["Old.Tests"] = new FakeRunner { Coverage = () => new CoverageResult([Test("old", 3, 4)], []) };

        await RunAsync("--project", "src/Shop", "--project", "old/Shop", "-t", "tests/*");

        Assert.Equal(
            [("New.Tests.dll", "Shop"), ("Old.Tests.dll", "Shop-2")],
            _cli.RunnerOptions.Select(o => (Path.GetFileName(o.TestApplicationPath), Path.GetFileName(Path.GetDirectoryName(Assert.Single(o.MutatedAssemblyPaths))!))).Order());
    }

    [Fact]
    public async Task Projects_of_several_languages_get_one_report_and_one_score()
    {
        Tests("Shop.Tests", [1, 2], [1, 2], "Shop");
        _web.Verdict = (id, tests) => new MutantRunResult(id == 1 ? MutantStatus.Killed : MutantStatus.Survived, tests[0], TimeSpan.FromMilliseconds(3));

        (int exit, string output, string error) = await RunAsync("--project", "src/Shop", "--project", "web", "--incremental");

        Assert.Equal((0, ""), (exit, error));
        Assert.Contains("mutate.net V: 1 of 2: src/Shop/Shop.csproj\n", output, StringComparison.Ordinal);
        Assert.Contains("mutate.net V: 2 of 2: web/package.json\n", output, StringComparison.Ordinal);
        MutationReport report = await ReportAsync();
        Assert.Equal(["csharp", "javascript"], report.Projects.Select(p => p.Language));
        Assert.Equal([1, 2, 3, 4], report.Projects.SelectMany(p => p.Files.SelectMany(f => f.Mutants.Select(m => m.Id))));
        Assert.Equal(75, report.Score.Score);
        Assert.Contains("All projects  2\n", output, StringComparison.Ordinal);
        Assert.Contains("\nCode coverage: ", output[output.IndexOf("All projects", StringComparison.Ordinal)..], StringComparison.Ordinal);
        Assert.Contains("Tests     2, 4 mutants tested, 0 reused from earlier runs\n", output, StringComparison.Ordinal);
        // Each language keeps files of its own, and an incremental file of its own.
        Assert.Equal(2, (await ReportAsync(".mutate/projects/web/mutate-report.json")).Score.Total);
        Assert.True(File.Exists(_cli.PathOf("mutate-incremental.dotnet.json")));
        Assert.True(File.Exists(_cli.PathOf("mutate-incremental.web.json")));
    }

    [Fact]
    public async Task Each_project_of_the_settings_uses_those_of_its_language()
    {
        _cli.Write("mutate.json", """
            {
              "projects": ["src/Shop", "src/Tax", "web"],
              "mutate": ["!**/Generated/**"],
              "thresholds": { "break": 1 },
              "languages": {
                "fsharp": { "mutate": ["**/*.fs"] },
                "javascript": { "thresholds": { "break": 100 } }
              }
            }
            """);

        _cli.Write("src/Tax/Tax.fs");
        var filters = new List<(int, int)>();
        _cli.Module.Build = request =>
        {
            filters.Add((request.Filter.IncludeFiles.Count, request.Filter.ExcludeFiles.Count));
            return Result(request, "csharp", Mutant(request.FirstMutantId));
        };

        (int exit, string output, string error) = await _cli.RunAsync("--no-test");

        Assert.Equal("", error);
        Assert.Equal([(0, 1), (1, 0)], filters);
        Assert.Contains("2 of 2: web", output, StringComparison.Ordinal);
        Assert.Equal(CliApp.Success, exit);
    }

    [Fact]
    public async Task CSharp_and_FSharp_can_have_test_projects_of_their_own()
    {
        Tests("Shop.Tests", [1, 2, 3, 4], [1], "Shop", "Tax");
        Tests("Tax.Tests", [1, 2, 3, 4], [1], "Shop", "Tax");
        _cli.Write("mutate.json", """
            {
              "projects": ["src/Shop", "src/Tax"],
              "languages": { "fsharp": { "testProjects": ["tests/Tax.Tests"] }, "csharp": { "testProjects": ["tests/Shop.Tests"] } }
            }
            """);

        (_, string output, _) = await _cli.RunAsync("--verbose");

        Assert.Contains("Shop.csproj (tests: Shop.Tests)", output, StringComparison.Ordinal);
        Assert.Contains("Tax.fsproj (tests: Tax.Tests)", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_json_summary_lists_the_projects()
    {
        Tests("Shop.Tests", [1, 2], [1, 2], "Shop");

        (_, string output, _) = await RunAsync("--project", "src/Shop", "--project", "web", "--format", "json");

        JsonElement summary = JsonElement.Parse(output);
        Assert.Equal("projects", summary.GetProperty("kind").GetString());
        Assert.False(summary.TryGetProperty("target", out _));
        Assert.Equal(["~/src/Shop/Shop.csproj", "~/web/package.json"], summary.GetProperty("targets").EnumerateArray().Select(t => t.GetString()));
        Assert.Equal((4, 2, 4), (summary.GetProperty("counts").GetProperty("total").GetInt32(), summary.GetProperty("tests").GetInt32(), summary.GetProperty("tested").GetInt32()));
    }

    [Fact]
    public async Task A_language_that_cannot_run_costs_only_its_own_projects()
    {
        Tests("Shop.Tests", [1, 2], [1, 2], "Shop");
        _cli.Write("api/go.mod", "module api");

        (int exit, _, string error) = await RunAsync("--project", "api", "--project", "src/Shop", "--project", "web");

        Assert.Equal(CliApp.Failure, exit);
        Assert.Equal("No go here.\n1 of 3 project(s) failed; the report has the others' results.\n", error);
        MutationReport report = await ReportAsync();
        Assert.Equal([("Shop", 0), ("web", 0), ("api", 1)], report.Projects.Select(p => (p.Name == "shop" ? "web" : p.Name, p.Errors.Count)).OrderBy(p => p.Count));
        Assert.Equal(4, report.Score.Total);
    }

    [Theory]
    [InlineData("--max-mutants 0", "{}", "--max-mutants (\"maxMutants\") must be at least 1.")]
    [InlineData("", """{ "languages": { "javascript": { "maxMutants": 0 } } }""", "--max-mutants (\"maxMutants\") must be at least 1.")]
    public async Task Options_are_checked_for_the_run_and_for_each_language(string options, string settings, string message)
    {
        _cli.Write("mutate.json", settings);

        (int exit, _, string error) = await RunAsync(["--no-test", "--project", "src/Shop", "--project", "web", .. options.Split(' ', StringSplitOptions.RemoveEmptyEntries)]);

        (exit, error).ShouldBe((CliApp.UsageError, message + "\n"));
    }

    [Fact]
    public async Task A_project_whose_run_breaks_down_costs_only_itself()
    {
        _cli.Module.Build = _ => throw new NotSupportedException("Something nobody thought of.");

        (int exit, _, string error) = await RunAsync("--no-test", "--project", "src/Shop", "--project", "web");

        (exit, error).ShouldBe((CliApp.Failure, "Something nobody thought of.\n1 of 2 project(s) failed; the report has the others' results.\n"));
        (await ReportAsync()).Projects.Select(p => (p.Name, string.Join('|', p.Errors))).ShouldBe([("Shop", "Something nobody thought of."), ("shop", "")]);
    }

    [Fact]
    public async Task The_report_has_the_language_of_a_project_that_broke_down()
    {
        _cli.Module.Build = _ => throw new NotSupportedException("no");
        _cli.Host = _cli.Host with { Node = _ => throw new NotSupportedException("no"), BuildSolution = (_, _, _, _) => throw new NotSupportedException("no") };
        Tests("A.Tests", [], [], "Shop", "Tax");
        Tests("B.Tests", [], [], "Shop", "Tax");

        await RunAsync("--project", "src/Shop", "--project", "src/Tax", "--project", "web");

        (await ReportAsync()).Projects.Select(p => (p.Name, p.Language)).ShouldBe([("Shop", "csharp"), ("Tax", "fsharp"), ("web", "javascript")]);
    }

    [Fact]
    public async Task CSharp_and_FSharp_together_follow_the_settings_of_CSharp()
    {
        _cli.Write("mutate.json", """{ "projects": ["src/Tax", "src/Shop", "web"], "languages": { "csharp": { "failOnSurvivors": true } } }""");
        Tests("A.Tests", [1, 2, 3, 4], [], "Shop", "Tax");

        (int exit, _, _) = await _cli.RunAsync();

        exit.ShouldBe(CliApp.SurvivorsFound);
    }

    [Fact]
    public async Task Tests_of_a_project_that_failed_do_not_run_for_another_of_its_name()
    {
        _cli.Write("old/Shop/Shop.csproj", "<Project />");
        Tests("New.Tests", [1, 2], [1, 2], "Shop");
        _cli.Write("tests/Old.Tests/Old.Tests.csproj", """<Project><ItemGroup><ProjectReference Include="../../old/Shop/Shop.csproj" /></ItemGroup></Project>""");
        _cli.Write("tests/Old.Tests/bin/Shop.dll");
        _cli.Runners["Old.Tests"] = new FakeRunner();
        string failing = _cli.PathOf("src", "Shop", "Shop.csproj");
        _cli.Module.Build = request => request.ProjectPath == failing
            ? throw new InvalidOperationException("no reference")
            : Result(request, "csharp", Mutant(request.FirstMutantId));

        await RunAsync("--project", "src/Shop", "--project", "old/Shop", "-t", "tests/*");

        _cli.RunnerOptions.Select(o => Path.GetFileName(o.TestApplicationPath)).ShouldBe(["Old.Tests.dll"]);
    }

    [Fact]
    public async Task A_dashboard_sees_the_projects_one_after_another()
    {
        var dashboard = new FakeDashboard();
        _cli.Host = _cli.Host with { LiveConnection = dashboard.Connect, Http = () => new HttpClient(new NoNetwork()) };
        _cli.Variables[DashboardReporter.ApiKeyVariable] = "key";
        _cli.Write("other/web/package.json", """{ "name": "other" }""");

        (int exit, _, _) = await RunAsync("--project", "web", "--project", "other/web", "--time-budget", "1h", "--dashboard-live", "--dashboard-url", "https://d", "--dashboard-project", "p", "--dashboard-version", "v");

        LiveRunUpdate last = dashboard.Sent.OfType<LiveRunUpdate>().Last();
        Assert.Multiple(
            () => exit.ShouldBe(CliApp.Success),
            () => (last.Done, last.ToTest).ShouldBe((4, 4)),
            () => dashboard.Sent.OfType<LiveRunUpdate>().Select(u => u.Phase).ShouldContain(p => p != "starting"),
            () => dashboard.Sent.OfType<LiveRunUpdate>().SelectMany(u => u.Results).Select(r => r.Id).Order().ShouldBe([1, 2, 3, 4]));
    }

    [Fact]
    public async Task Projects_in_folders_of_one_name_get_folders_of_their_own()
    {
        _cli.Write("other/web/package.json", """{ "name": "other" }""");
        _cli.Write("third/web/package.json", """{ "name": "third" }""");

        (int exit, _, _) = await RunAsync("--no-test", "--time-budget", "60", "--project", "web", "--project", "other/web", "--project", "third/web");

        Assert.Multiple(
            () => exit.ShouldBe(CliApp.Success),
            () => Directory.GetDirectories(_cli.PathOf(".mutate", "projects")).Select(Path.GetFileName).Order().ShouldBe(["web", "web-2", "web-3"]));
    }

    [Fact]
    public void What_a_project_says_is_passed_on_and_kept()
    {
        using var next = new StreamWriter(new MemoryStream(), System.Text.Encoding.Latin1) { AutoFlush = true };
        using var said = new ProjectsRun.KeptWriter(next);

        said.Write('a');
        said.Write("b");
        said.WriteLine("c");

        (said.ToString(), System.Text.Encoding.Latin1.GetString(((MemoryStream)next.BaseStream).ToArray()), said.Encoding).ShouldBe(("abc" + Environment.NewLine, "abc" + Environment.NewLine, next.Encoding));
    }

    [Theory]
    [InlineData("All.slnx", "web/package.json", "csharp js fsharp")]
    [InlineData(null, "a/A.csproj web/package.json", "csharp js fsharp")]
    [InlineData(null, "a/A.fsproj web/package.json", "fsharp js")]
    [InlineData(null, "go/go.mod web/package.json", "go js")]
    public void The_languages_of_a_run(string? solution, string projects, string expected) =>
        string.Join(' ', ProjectsRun.Languages(new ProjectSelection(solution, projects.Split(' '), []))).ShouldBe(expected);

    [Fact]
    public async Task What_a_run_over_several_languages_says()
    {
        Tests("Shop.Tests", [1, 2], [1, 2], "Shop", "Bills");

        (int exit, string output, _) = await RunAsync("--project", "src/Shop", "--project", "src/Bills", "--project", "web", "--no-code-coverage");

        string[] lines = output.Split('\n');
        int end = Array.IndexOf(lines, "All projects  3");
        Assert.Multiple(
            () => exit.ShouldBe(CliApp.Success),
            () => lines[0].ShouldBe("mutate.net V: 1 of 2: src/Shop/Shop.csproj, src/Bills/Bills.csproj"),
            // A line between the projects.
            () => lines[Array.IndexOf(lines, "mutate.net V: 2 of 2: web/package.json") - 1].ShouldBe(""),
            () => string.Join('\n', lines[(end - 1)..]).ShouldBe("""

                All projects  3
                  Shop          2 mutants      2 killed      0 stopped      0 survived  score 100.0%
                  Bills         2 mutants      0 killed      0 stopped      0 survived  score   0.0%
                  shop          2 mutants      2 killed      0 stopped      0 survived  score 100.0%
                Tests     2, 4 mutants tested, 0 reused from earlier runs
                  total               0 ms
                Report            ~/.mutate/mutate-report.json

                Mutants   6: Killed 66.7% (4) · Survived 0% · No coverage 33.3% (2)
                Not counted as mutants: Compile error 0
                Score     66.7% ⚠ warning: between low 60% and high 80% (covered code: 100.0%)
                Threshold high 80% · low 60% · break off: passed

                """.ReplaceLineEndings("\n")));
    }

    [Fact]
    public async Task A_solution_goes_with_projects_of_other_languages()
    {
        Tests("All.Tests", [1, 2, 3, 4], [1, 2, 3, 4], "Shop", "Tax");
        _cli.Write("Shop.slnx", """<Solution><Project Path="src/Shop/Shop.csproj" /><Project Path="src/Tax/Tax.fsproj" /><Project Path="tests/All.Tests/All.Tests.csproj" /></Solution>""");

        (int exit, string output, string error) = await RunAsync("--solution", "Shop.slnx", "--project", "web");

        MutationReport report = await ReportAsync();
        Assert.Multiple(
            () => (exit, error).ShouldBe((CliApp.Success, "")),
            () => output.ShouldStartWith("mutate.net V: 1 of 2: Shop.slnx\n", Case.Sensitive),
            () => report.Projects.Select(p => p.Name).ShouldBe(["Shop", "Tax", "shop"]));
    }

    [Theory]
    // Two mutants of each project, half a minute each.
    [InlineData(30, 60, 2, "The run is incomplete (The budget ran out before other/web/package.json.; The budget ran out before third/web/package.json.). Exiting with code 4.\n")]
    [InlineData(29.75, 60, 3, "The run is incomplete (--time-budget 1s ran out with 1 not started (1 of 2 mutants that needed a test run).). Exiting with code 4.\nThe run is incomplete (--time-budget 1s ran out with 1 not started (1 of 2 mutants that needed a test run).; The budget ran out before third/web/package.json.). Exiting with code 4.\n")]
    [InlineData(10, 60, 6, "")]
    [InlineData(10, 1000, 6, "")]
    public async Task A_time_budget_is_for_all_projects(double seconds, int budget, int tested, string expected)
    {
        _cli.Write("other/web/package.json", """{ "name": "other" }""");
        _cli.Write("third/web/package.json", """{ "name": "third" }""");
        _web.Verdict = (_, tests) =>
        {
            _cli.Time.Advance(TimeSpan.FromSeconds(seconds));
            return new MutantRunResult(MutantStatus.Killed, tests[0], TimeSpan.FromMilliseconds(3));
        };

        (_, string output, string error) = await RunAsync("--project", "web", "--project", "other/web", "--project", "third/web", "--time-budget", $"{budget}s");

        Assert.Multiple(
            () => error.ShouldBe(expected),
            () => _web.Runs.Count.ShouldBe(tested),
            () => output.Contains("mutate.net V: 3 of 3: third/web/package.json\n  not run: The budget ran out before third/web/package.json.\n", StringComparison.Ordinal).ShouldBe(tested < 6));
    }

    [Fact]
    public async Task Reports_of_the_run_and_uploads_are_for_all_projects_together()
    {
        using var network = new RecordingNetwork();
        _cli.Host = _cli.Host with { Http = () => new HttpClient(network, disposeHandler: false) };
        _cli.Variables[DashboardReporter.ApiKeyVariable] = "key";
        Tests("Shop.Tests", [1, 2], [1, 2], "Shop");

        (int exit, string output, string error) = await _cli.RunAsync("--project", "src/Shop", "--project", "web", "--reporter", "markdown", "--reporter", "dashboard", "--dashboard-url", "https://d", "--dashboard-project", "p", "--dashboard-version", "v");

        Assert.Multiple(
            () => exit.ShouldBe(CliApp.Success),
            () => network.Addresses.ShouldHaveSingleItem().ShouldStartWith("https://d/", Case.Sensitive),
            () => Directory.GetFiles(_cli.PathOf(".mutate", "projects", "web"), "mutate-report*").Select(Path.GetFileName).ShouldBe(["mutate-report.json"]),
            () => output.ShouldContain("\nReport            ~/.mutate/mutate-report.md\n", Case.Sensitive),
            () => output.ShouldContain("https://d", Case.Sensitive),
            () => error.ShouldBeEmpty());
    }

    private sealed class RecordingNetwork : HttpMessageHandler
    {
        public List<string> Addresses { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Addresses.Add(request.RequestUri!.ToString());
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent("{}") });
        }
    }

    [Theory]
    // The part's own threshold, and that of the whole run, which one part alone does not reach.
    [InlineData("""{ "languages": { "javascript": { "thresholds": { "break": 60 } } } }""", CliApp.ScoreBelowBreak, "Mutation score 50.00% is below the break threshold of 60%. Exiting with code 3.\n")]
    [InlineData("""{ "thresholds": { "break": 60 } }""", CliApp.Success, "")]
    [InlineData("""{ "languages": { "javascript": { "failOnSurvivors": true } } }""", CliApp.SurvivorsFound, "1 mutant(s) survived and --fail-on-survivors is set. Exiting with code 5.\n")]
    [InlineData("""{ "failOnSurvivors": true }""", CliApp.SurvivorsFound, "1 mutant(s) survived and --fail-on-survivors is set. Exiting with code 5.\n")]
    [InlineData("""{ "languages": { "csharp": { "failOnSurvivors": true }, "javascript": { "thresholds": { "break": 60 } } } }""", CliApp.ScoreBelowBreak, "Mutation score 50.00% is below the break threshold of 60%. Exiting with code 3.\n")]
    [InlineData("{}", CliApp.Success, "")]
    public async Task A_language_can_have_a_threshold_of_its_own(string settings, int expected, string message)
    {
        _cli.Write("mutate.json", settings);
        Tests("Shop.Tests", [1, 2], [1, 2], "Shop");
        _web.Verdict = (id, tests) => new MutantRunResult(id == 1 ? MutantStatus.Killed : MutantStatus.Survived, tests[0], TimeSpan.FromMilliseconds(3));

        (int exit, _, string error) = await RunAsync("--project", "src/Shop", "--project", "web");

        (exit, error).ShouldBe((expected, message));
    }

    [Fact]
    public async Task The_first_threshold_that_a_language_misses_decides()
    {
        _cli.Write("mutate.json", """{ "languages": { "csharp": { "failOnSurvivors": true }, "javascript": { "thresholds": { "break": 60 } } } }""");
        Tests("Shop.Tests", [1, 2], [1], "Shop");
        _web.Verdict = (id, tests) => new MutantRunResult(id == 1 ? MutantStatus.Killed : MutantStatus.Survived, tests[0], TimeSpan.FromMilliseconds(3));

        (int exit, _, string error) = await RunAsync("--project", "src/Shop", "--project", "web");

        (exit, error).ShouldBe((CliApp.SurvivorsFound, "1 mutant(s) survived and --fail-on-survivors is set. Exiting with code 5.\nMutation score 50.00% is below the break threshold of 60%. Exiting with code 3.\n"));
    }

    [Fact]
    public async Task The_summary_has_the_thresholds_of_the_run()
    {
        Tests("Shop.Tests", [1, 2], [1, 2], "Shop");

        (_, string output, _) = await RunAsync("--project", "src/Shop", "--project", "web", "--break-at", "33", "--format", "json");

        JsonElement.Parse(output).GetProperty("thresholds").GetProperty("break").GetDouble().ShouldBe(33);
    }

    [Theory]
    [InlineData("web", "api", CliApp.UsageError)]
    [InlineData("api", "web", CliApp.Failure)]
    public async Task The_first_failure_decides(string first, string second, int expected)
    {
        _cli.Write("api/go.mod", "module api");
        _cli.Write("mutate.json", """{ "languages": { "javascript": { "testRunner": "none" } } }""");

        (int exit, _, string error) = await RunAsync("--no-test", "--project", "src/Shop", "--project", first, "--project", second);

        Assert.Multiple(
            () => exit.ShouldBe(expected),
            () => error.ShouldEndWith("\n2 of 3 project(s) failed; the report has the others' results.\n", Case.Sensitive));
    }

    [Theory]
    [InlineData("fsproj", "fsharp", "mutate.fsharp.json")]
    [InlineData("csproj", "csharp", "mutate.csharp.json")]
    public async Task DotNet_projects_use_the_settings_of_their_language(string extension, string language, string file)
    {
        // The project has another name than its folder.
        _cli.Write($"src/Store/Sales.{extension}", "<Project />");
        _cli.Write(file, """{ "excludeMutators": ["arith.*", "rel.*"] }""");
        _cli.Module.Build = request => throw new NotSupportedException($"{request.Filter.ExcludeMutators.Count} excluded");

        await RunAsync("--no-test", "--project", $"src/Store/Sales.{extension}", "--project", "web");

        ReportProject project = (await ReportAsync()).Projects[0];
        (project.Name, project.Language, project.Errors.ShouldHaveSingleItem()).ShouldBe(("Sales", language, "2 excluded"));
    }

    [Fact]
    public async Task A_run_that_is_cancelled_or_out_of_disk_space_does_not_go_on()
    {
        _cli.Module.Build = _ => throw new OperationCanceledException();
        await Should.ThrowAsync<OperationCanceledException>(() => RunAsync("--no-test", "--project", "src/Shop", "--project", "web"));

        _cli.Module.Build = _ => throw new IOException("full", OperatingSystem.IsWindows() ? unchecked((int)0x80070070) : 28);
        (int exit, string output, _) = await RunAsync("--no-test", "--project", "src/Shop", "--project", "web");
        Assert.Multiple(
            () => exit.ShouldBe(CliApp.Failure),
            () => output.ShouldNotContain("2 of 2"));
    }

    [Fact]
    public async Task Each_project_says_the_details_when_asked()
    {
        (_, string output, _) = await RunAsync("--no-test", "--verbose", "--project", "src/Shop", "--project", "web");

        output.ShouldContain("placing mutants in 0.0 s\n", Case.Sensitive);
    }

    [Theory]
    [InlineData(new[] { "--break-at", "80" }, 3)]
    [InlineData(new[] { "--break-at", "70" }, 0)]
    [InlineData(new[] { "--fail-on-survivors" }, 5)]
    [InlineData(new[] { "--max-mutants", "3" }, 4)]
    [InlineData(new[] { "--max-mutants", "2" }, 4)]
    public async Task Thresholds_and_budgets_count_over_all_projects(string[] args, int expected)
    {
        Tests("Shop.Tests", [1, 2], [1], "Shop");

        (int exit, _, _) = await RunAsync(["--project", "src/Shop", "--project", "web", .. args]);

        Assert.Equal(expected, exit);
        int budget = args[0] == "--max-mutants" ? int.Parse(args[1], System.Globalization.CultureInfo.InvariantCulture) : 4;
        Assert.Equal(budget, _cli.Runners.Values.Cast<FakeRunner>().Append(_web).Sum(r => r.Runs.Count));
    }

    [Fact]
    public async Task A_list_of_projects_says_what_it_does_without_a_solution()
    {
        Tests("Shop.Tests", [1, 2], [1, 2], "Shop");
        Tests("Bills.Tests", [3, 4], [3, 4], "Bills");

        (int exit, string output, string error) = await RunAsync("--project", "src/Shop", "--project", "src/Bills", "--verbose");

        Assert.Multiple(
            () => (exit, error).ShouldBe((CliApp.Success, "")),
            () => output.ShouldContain("mutate.net V: mutating 2 project(s) with 2 test project(s)\n", Case.Sensitive),
            () => output.ShouldContain("mutate.net V: building 2 test projects\n", Case.Sensitive),
            () => output.ShouldContain($"  test project: ~/tests/Shop.Tests/Shop.Tests.csproj (Shop)\n", Case.Sensitive),
            () => output.ShouldNotContain("solution: "),
            () => _solutionBuilds.ShouldHaveSingleItem().ShouldNotContain("\\"),
            () => File.Exists(_cli.PathOf(".mutate", "projects", "tests.slnx")).ShouldBeTrue());
    }

    [Theory]
    [InlineData("src/Shop/*", "Shop")]
    [InlineData("None", null)]
    public async Task The_project_filter_of_a_list_starts_from_the_settings_folder(string filter, string? project)
    {
        _cli.Write("mutate.json", $$"""{ "projects": ["src/Shop", "src/Bills"], "projectFilter": ["{{filter}}"] }""");

        (int exit, _, string error) = await RunAsync("--no-test");

        Assert.Multiple(
            () => (exit, error).ShouldBe(project is null ? (CliApp.UsageError, "No project in the projects given to mutate. Check --project-filter.\n") : (CliApp.Success, "")),
            () => string.Join(' ', _cli.Module.Requests.Select(r => Path.GetFileName(r.OutputDirectory))).ShouldBe(project ?? ""));
    }

    [Fact]
    public async Task Since_looks_at_the_repository_of_the_first_project()
    {
        Tests("All.Tests", [1, 2, 3, 4], [1, 2, 3, 4], "Shop", "Bills");
        _cli.Write("src/Shop/Shop.cs", "class Shop;");
        GitRepository.Commit(_cli.Root);

        (int exit, string output, string error) = await RunAsync("--project", "src/Shop", "--project", "src/Bills", "--since", "HEAD");

        Assert.Multiple(
            () => (exit, error).ShouldBe((CliApp.Success, "")),
            () => output.ShouldContain("4 unchanged and skipped", Case.Sensitive));
    }

    /// <summary>What an F# project alone gets, with a module of its own.</summary>
    [Fact]
    public async Task FSharp_projects_need_no_CSharp()
    {
        _cli.Write("src/Vat/Vat.fsproj", "<Project />");
        FakeRunner tests = Tests("Tax.Tests", [1, 2], [1, 2], "Tax");
        _cli.Write("tests/Tax.Tests/Tax.Tests.csproj", """<Project><ItemGroup><ProjectReference Include="../../src/Tax/Tax.fsproj" /><ProjectReference Include="../../src/Vat/Vat.fsproj" /><PackageReference Include="Microsoft.Playwright" /><PackageReference Include="CsCheck" /></ItemGroup></Project>""");
        _cli.Write("tests/Tax.Tests/Laws.cs", "class Laws { void Runs() => Gen.Int.Sample(Add); }");
        var fsharp = new FakeModule("fsharp") { Build = request => Result(request, "fsharp", Mutant(request.FirstMutantId)) };
        _cli.Host = _cli.Host with { CSharp = _ => throw new InvalidOperationException("No C# here."), FSharp = _ => fsharp };

        (int exit, string output, string error) = await RunAsync("--project", "src/Tax", "--project", "src/Vat");

        Assert.Multiple(
            () => (exit, error).ShouldBe((CliApp.Success, "")),
            () => fsharp.Requests.Count.ShouldBe(2),
            // F# has no mutators for them, but its tests wait for a browser.
            () => output.ShouldNotContain("tests found: added"),
            () => tests.Runs.Count.ShouldBe(2),
            () => _cli.RunnerOptions.ShouldHaveSingleItem().HitCountsVary.ShouldBeTrue());
    }

    [Fact]
    public async Task Each_language_finds_the_tests_of_its_projects()
    {
        Tests("Shop.Tests", [1, 2], [1, 2], "Shop");
        Tests("Tax.Tests", [3, 4], [3, 4], "Tax");
        var fsharp = new FakeModule("fsharp") { Build = _ => throw new InvalidOperationException("no F# compiler") };
        _cli.Host = _cli.Host with { FSharp = _ => fsharp };

        (int exit, _, string error) = await RunAsync("--project", "src/Shop", "--project", "src/Tax");

        MutationReport report = await ReportAsync();
        Assert.Multiple(
            () => (exit, error).ShouldBe((CliApp.Failure, "Tax: Tax could not be loaded: no F# compiler\n1 of 2 project(s) failed; the report has the others' results.\n")),
            () => report.Projects.Select(p => (p.Name, p.Language)).ShouldBe([("Shop", "csharp"), ("Tax", "fsharp")]),
            () => _cli.RunnerOptions.Select(o => Path.GetFileName(o.TestApplicationPath)).ShouldBe(["Shop.Tests.dll"]));
    }

    [Theory]
    [InlineData("""{ "languages": { "fsharp": { "testProjects": ["none/**"] } } }""")]
    [InlineData("""{ "languages": { "csharp": { "testProjects": ["none/**"] } } }""")]
    public async Task Tests_that_one_language_names_must_be_there(string settings)
    {
        _cli.Write("mutate.json", settings);

        (int exit, _, string error) = await RunAsync("--project", "src/Shop", "--project", "src/Tax");

        (exit, error).ShouldBe((CliApp.UsageError, "No test project matches 'none/**'.\n"));
    }

    [Theory]
    [InlineData("Tax", "Tax.Tests")]
    [InlineData("Shop", "Shop.Tests")]
    public async Task Tests_of_a_language_without_projects_are_not_looked_at(string filter, string tests)
    {
        Tests("Shop.Tests", [1, 2], [1, 2], "Shop");
        Tests("Tax.Tests", [1, 2], [1, 2], "Tax");
        _cli.Write("mutate.json", """{ "languages": { "csharp": { "testProjects": ["tests/Shop.Tests"] }, "fsharp": { "testProjects": ["tests/Tax.Tests"] } } }""");

        (int exit, string output, _) = await RunAsync("--project", "src/Shop", "--project", "src/Tax", "--project-filter", filter);

        Assert.Multiple(
            () => exit.ShouldBe(CliApp.Success),
            () => output.ShouldNotContain("not run"),
            () => _cli.RunnerOptions.Select(o => Path.GetFileNameWithoutExtension(o.TestApplicationPath)).ShouldBe([tests]));
    }

    [Fact]
    public async Task An_assembly_has_the_name_it_was_built_with()
    {
        // The project file does not say it: the name can come from a Directory.Build.props.
        Tests("Shop.Tests", [1], [1]);
        _cli.Write("tests/Shop.Tests/Shop.Tests.csproj", """<Project><ItemGroup><ProjectReference Include="../../src/Shop/Shop.csproj" /></ItemGroup></Project>""");
        _cli.Write("tests/Shop.Tests/bin/Store.dll");
        _cli.Module.Build = request => new MutationBuildResult
        {
            ProjectName = "Shop", ProjectPath = request.ProjectPath, Language = "csharp", Mutants = [Mutant(request.FirstMutantId)], Timings = Timings(),
            ArtifactPath = Path.Combine(request.OutputDirectory, request.ProjectPath.EndsWith("Shop.csproj", StringComparison.Ordinal) ? "Store.dll" : "Bills.dll"),
        };

        await RunAsync("--project", "src/Shop", "--project", "src/Bills", "-t", "tests/*");

        _cli.RunnerOptions.ShouldHaveSingleItem().MutatedAssemblyPaths.Select(Path.GetFileName).ShouldBe(["Store.dll"]);
    }

    [Fact]
    public async Task An_assembly_of_the_same_name_that_was_not_mutated_is_left_alone()
    {
        // Both make Store.dll, and only the new one can be mutated.
        _cli.Write("src/Shop/Shop.csproj", "<Project><PropertyGroup><AssemblyName>Store</AssemblyName></PropertyGroup></Project>");
        _cli.Write("old/Shop/Old.csproj", "<Project><PropertyGroup><AssemblyName>Store</AssemblyName></PropertyGroup></Project>");
        Tests("New.Tests", [1], [1], "Shop");
        _cli.Write("tests/New.Tests/bin/Store.dll");
        _cli.Write("tests/Old.Tests/Old.Tests.csproj", """<Project><ItemGroup><ProjectReference Include="../../old/Shop/Old.csproj" /></ItemGroup></Project>""");
        _cli.Write("tests/Old.Tests/bin/Store.dll");
        _cli.Module.Build = request => request.ProjectPath.EndsWith("Old.csproj", StringComparison.Ordinal)
            ? throw new InvalidOperationException("too old")
            : new MutationBuildResult { ProjectName = "Shop", ProjectPath = request.ProjectPath, Language = "csharp", Mutants = [Mutant(1)], ArtifactPath = Path.Combine(request.OutputDirectory, "Store.dll"), Timings = Timings() };

        await RunAsync("--project", "src/Shop", "--project", "old/Shop", "-t", "tests/*");

        _cli.RunnerOptions.Select(o => Path.GetFileName(o.TestApplicationPath)).ShouldBe(["New.Tests.dll"]);
    }

    [Fact]
    public async Task Reports_over_languages_show_generated_code()
    {
        _cli.Module.Build = request => new MutationBuildResult
        {
            ProjectName = "Shop", ProjectPath = request.ProjectPath, Language = "csharp", Mutants = [Mutant(1, file: "Made.g.cs")], Timings = Timings(),
            ArtifactPath = Path.Combine(request.OutputDirectory, "Shop.dll"),
            SourceTexts = new Dictionary<string, string> { ["Made.g.cs"] = "// made\n\nif (a < b)\n" },
        };

        // Bills makes it a run of several C# projects.
        await _cli.RunAsync("--no-test", "--project", "src/Shop", "--project", "src/Bills", "--project", "web", "--reporter", "stryker");
        string several = _cli.Read(".mutate/" + StrykerReport.FileName);
        await _cli.RunAsync("--no-test", "--project", "src/Shop", "--project", "web", "--reporter", "stryker");
        string one = _cli.Read(".mutate/" + StrykerReport.FileName);

        Assert.Multiple(
            () => several.ShouldContain("// made", Case.Sensitive),
            () => one.ShouldContain("// made", Case.Sensitive));
    }

    [Fact]
    public async Task A_list_is_named_by_its_projects_in_JSON()
    {
        (int exit, string output, _) = await RunAsync("--no-test", "--format", "json", "--project", "src/Shop", "--project", "src/Tax");

        JsonElement result = JsonElement.Parse(output);
        Assert.Multiple(
            () => exit.ShouldBe(CliApp.Success),
            () => result.GetProperty("kind").GetString().ShouldBe("projects"),
            () => result.TryGetProperty("target", out _).ShouldBeFalse(),
            () => result.GetProperty("targets").EnumerateArray().Select(t => Path.GetFileName(t.GetString())).ShouldBe(["Shop.csproj", "Tax.fsproj"]));
    }

    [Fact]
    public async Task Globs_for_all_files_of_a_language_are_for_that_language()
    {
        var fsharp = new FakeModule("fsharp");
        _cli.Host = _cli.Host with { FSharp = _ => fsharp };

        await RunAsync("--no-test", "--project", "src/Shop", "--project", "src/Tax", "--mutate", "**/*.cs", "--mutate", "**/*.fs");

        Assert.Multiple(
            () => _cli.Module.Requests.ShouldHaveSingleItem().Filter.IncludeFiles.ShouldBe(["**/*.cs"]),
            () => fsharp.Requests.ShouldHaveSingleItem().Filter.IncludeFiles.ShouldBe(["**/*.fs"]));
    }

    [Theory]
    [InlineData(CliApp.ScoreBelowBreak, "Tax", "Vat")]
    [InlineData(CliApp.Success, "Tax", "Shop")]
    public async Task FSharp_projects_alone_follow_the_settings_of_FSharp(int expected, params string[] projects)
    {
        _cli.Write("src/Vat/Vat.fsproj", "<Project />");
        _cli.Write("mutate.json", """{ "languages": { "fsharp": { "thresholds": { "high": 90, "low": 90, "break": 90 } } } }""");
        Tests("All.Tests", [1, 2, 3, 4], [1], [.. projects.Where(p => p != "Vat")]);
        if (projects.Contains("Vat"))
        {
            _cli.Write("tests/All.Tests/All.Tests.csproj", """<Project><ItemGroup><ProjectReference Include="../../src/Tax/Tax.fsproj" /><ProjectReference Include="../../src/Vat/Vat.fsproj" /></ItemGroup></Project>""");
        }

        (int exit, _, _) = await RunAsync([.. projects.SelectMany(p => (string[])["--project", "src/" + p])]);

        exit.ShouldBe(expected);
    }

    [Fact]
    public async Task FSharp_projects_do_not_need_CSharp_support()
    {
        _cli.Write("src/Vat/Vat.fsproj", "<Project />");
        _cli.Write("components/core", "Add {0}.");
        _cli.Write("components/fsharp");

        string tax = (await RunAsync("--no-test", "--project", "src/Tax", "--project", "src/Vat")).Error;
        (int exit, _, string mixed) = await RunAsync("--no-test", "--project", "src/Tax", "--project", "src/Shop");

        Assert.Multiple(
            () => tax.ShouldBe(""),
            () => (exit, mixed).ShouldBe((CliApp.Failure, "This install of mutate.net has no C# support (component 'csharp'). Add csharp.\n")));
    }

    [Fact]
    public async Task A_dashboard_gets_a_list_as_the_repository_of_its_first_project()
    {
        var dashboard = new FakeDashboard();
        _cli.Host = _cli.Host with { LiveConnection = dashboard.Connect, Http = () => new HttpClient(new NoNetwork()) };
        _cli.Variables[DashboardReporter.ApiKeyVariable] = "key";
        GitRepository.Commit(_cli.Root);
        GitRepository.Git(_cli.Root, "remote", "add", "origin", "https://git.example/some/shop.git");

        await RunAsync("--no-test", "--project", "src/Shop", "--project", "src/Tax", "--dashboard-live", "--dashboard-url", "https://d", "--dashboard-version", "v");

        dashboard.Sent.OfType<LiveRunStart>().ShouldHaveSingleItem().Project.ShouldEndWith("some/shop", Case.Sensitive);
    }

    [Fact]
    public async Task Compiled_code_takes_one_project()
    {
        (int exit, _, string error) = await RunAsync("--project", "src/Shop", "--project", "web", "--wasm", "a.wasm");

        Assert.Equal((2, "Compiled code (--wasm, --native, --llvm) is mutated with one --project, the folder with its sources.\n"), (exit, error));
    }

    [Fact]
    public async Task Init_writes_a_list()
    {
        await _cli.RunAsync("init", "--config", "build/mutate.json", "--project", "src/Shop/Shop.csproj", "--project", "web", "--project", "!src/Old/**");

        JsonElement config = JsonElement.Parse(_cli.Read("build/mutate.json"));
        Assert.Equal(["../src/Shop/Shop.csproj", "../web", "!../src/Old/**"], config.GetProperty("projects").EnumerateArray().Select(p => p.GetString()!.Replace('\\', '/')));
        Assert.False(config.TryGetProperty("project", out _));
        Assert.False(config.TryGetProperty("mutate", out _));
    }
}

/// <summary>End to end on tests/fixtures/Solution: lists of projects, without its solution.</summary>
public sealed class ProjectsEndToEndTests(SolutionSample sample) : IClassFixture<SolutionSample>
{
    private async Task<MutationReport> RunAsync(string name, params string[] args)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        string folder = Path.Combine(sample.Root, name);
        var host = new CliHost { CurrentDirectory = Path.Combine(sample.Root, "Solution") };
        int exit = await CliApp.RunAsync([.. args, "--output", folder, "--concurrency", "2", "-r", "json"], "mutate", output, error, host, TestContext.Current.CancellationToken);
        Assert.True(exit == CliApp.Success, $"{output}\n{error}");
        await using FileStream stream = File.OpenRead(Path.Combine(folder, "mutate-report.json"));
        return (await MutationReport.ReadAsync(stream, TestContext.Current.CancellationToken))!;
    }

    private static Mutant[] Of(MutationReport report, string project) => [.. report.Projects.Single(p => p.Name == project).Files.SelectMany(f => f.Mutants)];

    [Fact]
    public async Task One_test_project_kills_mutants_of_two_assemblies()
    {
        MutationReport report = await RunAsync("one-test-project", "--test-project", "tests/Shop.Tests");

        Assert.Equal(["Geometry", "Pricing"], report.Projects.Select(p => p.Name));
        Assert.Contains(Of(report, "Geometry"), m => m.OriginalText == "width + height" && m.Status == MutantStatus.Killed);
        Assert.Contains(Of(report, "Pricing"), m => m.Status == MutantStatus.Killed);
        Assert.All(report.Projects.SelectMany(p => p.Files.SelectMany(f => f.Mutants)).Where(m => m.KillingTest is not null), m => Assert.StartsWith("Shop.Tests", m.KillingTest, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Several_test_projects_kill_mutants_of_one_assembly()
    {
        MutationReport report = await RunAsync("several-test-projects", "--project", "src/*", "--test-project", "tests/**/*.csproj");

        string[] killers = [.. Of(report, "Geometry").Select(m => m.KillingTest?.Split('.')[0]).OfType<string>().Distinct().Order(StringComparer.Ordinal)];
        Assert.Equal(["Geometry", "Shop"], killers);
    }
}
