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
              Bills         2 mutants      1 killed      1 survived  score  50.0%
              Shop          2 mutants      2 killed      0 survived  score 100.0%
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
            () => dashboard.Sent.OfType<LiveRunUpdate>().SelectMany(u => u.Results).Select(r => r.Id).Order().ShouldBe([1, 2, 3, 4]));
    }

    [Fact]
    public async Task Projects_in_folders_of_one_name_get_folders_of_their_own()
    {
        _cli.Write("other/web/package.json", """{ "name": "other" }""");

        (int exit, _, _) = await RunAsync("--no-test", "--time-budget", "60", "--project", "web", "--project", "other/web");

        Assert.Multiple(
            () => exit.ShouldBe(CliApp.Success),
            () => Directory.GetDirectories(_cli.PathOf(".mutate", "projects")).Select(Path.GetFileName).Order().ShouldBe(["web", "web-2"]));
    }

    [Fact]
    public void What_a_project_says_goes_to_both_writers()
    {
        using var first = new StringWriter();
        using var second = new StringWriter();
        using var both = new ProjectsRun.TeeWriter(first, second);

        both.Write('a');
        both.Write("b");
        both.WriteLine("c");

        (first.ToString(), second.ToString(), both.Encoding).ShouldBe(("abc" + Environment.NewLine, "abc" + Environment.NewLine, first.Encoding));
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
