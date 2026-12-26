using System.Text.Json;
using MutateNet.Core;
using MutateNet.Mtp;
using static MutateNet.Cli.Tests.Fakes;

namespace MutateNet.Cli.Tests;

/// <summary>The code coverage of the original code, next to the mutants: when it is measured, over what, and where it is told.</summary>
public sealed class CodeCoverageRunTests : IDisposable
{
    private readonly CliSandbox _cli = new();

    public CodeCoverageRunTests()
    {
        _cli.WriteShop();
        _cli.Coverage = (request, _) => Task.FromResult<IReadOnlyDictionary<string, CodeCoverage>>(Covered(request, 1));
    }

    public void Dispose() => _cli.Dispose();

    /// <summary>Four lines and two methods in each project of the request; one method and the lines given are covered.</summary>
    private static Dictionary<string, CodeCoverage> Covered(DotnetCoverageRequest request, params int[] lines) =>
        request.Projects.ToDictionary(p => p.ProjectPath, _ =>
        {
            var coverage = new CodeCoverage();
            for (int line = 1; line <= 4; line++)
            {
                coverage.AddLine("Shop.cs", line, lines.Contains(line));
            }

            coverage.AddMethod("Shop.cs", "Less", covered: true);
            coverage.AddMethod("Shop.cs", "More", covered: false);
            return coverage;
        });

    private Task<(int Exit, string Output, string Error)> RunAsync(params string[] args) =>
        _cli.RunAsync(["--project", "src/Shop/Shop.csproj", "--concurrency", "1", "--reporter", "json", .. args]);

    [Fact]
    public async Task The_summary_and_the_report_have_the_figures()
    {
        (int exit, string output, string error) = await RunAsync();

        Assert.Equal((0, ""), (exit, error));
        Assert.Contains("\nCode coverage: lines 25.0% (1/4) · branches none · methods 50.0% (1/2)\n", output, StringComparison.Ordinal);
        Assert.DoesNotContain("measuring code coverage", output, StringComparison.Ordinal);
        using JsonDocument report = JsonDocument.Parse(_cli.Read(".mutate/mutate-report.json"));
        Assert.Equal(1, report.RootElement.GetProperty("coverage").GetProperty("lines").GetProperty("covered").GetInt32());
        Assert.Equal("Shop.cs", report.RootElement.GetProperty("projects")[0].GetProperty("coverage").GetProperty("files")[0].GetProperty("path").GetString());
        Assert.False(Directory.Exists(_cli.PathOf(".mutate", "code-coverage")));
    }

    [Fact]
    public async Task The_tests_run_as_they_do_for_the_mutants()
    {
        await RunAsync("--test-filter", "Category=Fast", "--property-seed", "7", "--playwright-timeout-ms", "1234", "--keep-work");

        DotnetCoverageRequest request = Assert.Single(_cli.CoverageRequests);
        MtpTestRunnerOptions mutants = Assert.Single(_cli.RunnerOptions);
        Assert.Equal([(_cli.PathOf("src", "Shop", "Shop.csproj"), "Shop.dll")], request.Projects);
        Assert.Equal(mutants.TestApplicationPath, request.Tests.TestApplicationPath);
        Assert.Equal(_cli.PathOf(".mutate", "code-coverage", "0"), request.Tests.WorkingDirectory);
        Assert.True(request.Tests.KeepWorkingDirectory);
        Assert.NotNull(request.Tests.TestFilter);
        Assert.Equal(mutants.TestFilter!.ToString(), request.Tests.TestFilter.ToString());
        Assert.NotNull(request.Tests.PropertySeed);
        Assert.Equal(mutants.PropertySeed, request.Tests.PropertySeed);
        Assert.Equal(TimeSpan.FromMilliseconds(1234), request.Tests.PlaywrightTimeout);
    }

    [Fact]
    public async Task What_another_test_project_covers_is_added()
    {
        _cli.WriteTestProject("Shop.MoreTests", "Shop");
        _cli.Coverage = (request, _) => Task.FromResult<IReadOnlyDictionary<string, CodeCoverage>>(Covered(request, request.Tests.TestApplicationPath.Contains("More", StringComparison.Ordinal) ? [2, 3] : [1, 2]));

        (_, string output, _) = await RunAsync("--timings");

        Assert.Equal(2, _cli.CoverageRequests.Count);
        Assert.Equal(["0", "1"], _cli.CoverageRequests.Select(r => Path.GetFileName(r.Tests.WorkingDirectory)).Order());
        Assert.Contains("Code coverage: lines 75.0% (3/4)", output, StringComparison.Ordinal);
        Assert.Contains("  code coverage  ", output, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("--no-code-coverage")]
    [InlineData(null)]
    public async Task Turned_off_nothing_is_measured_or_told(string? option)
    {
        _cli.Write("mutate.json", option is null ? """{ "codeCoverage": false }""" : "{}");

        (int exit, string output, _) = await RunAsync(option is null ? [] : [option]);

        Assert.Equal(0, exit);
        Assert.Empty(_cli.CoverageRequests);
        Assert.DoesNotContain("Code coverage", output, StringComparison.Ordinal);
        Assert.DoesNotContain("\"coverage\"", _cli.Read(".mutate/mutate-report.json"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Without_figures_the_summary_says_why()
    {
        _cli.Coverage = (request, _) =>
        {
            var coverage = new CodeCoverage();
            coverage.AddNote("Shop.dll has no debug symbols (.pdb).");
            return Task.FromResult<IReadOnlyDictionary<string, CodeCoverage>>(new Dictionary<string, CodeCoverage> { [request.Projects[0].ProjectPath] = coverage });
        };

        (_, string output, _) = await RunAsync();

        Assert.Contains("\nCode coverage: not measured (Shop.dll has no debug symbols (.pdb))\n", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Waiting_for_slow_tests_is_a_step()
    {
        _cli.Coverage = async (request, token) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(2.5), token);
            return Covered(request, 1, 2);
        };

        (_, string output, _) = await RunAsync();

        Assert.Contains("mutate.net V: measuring code coverage\n", output, StringComparison.Ordinal);
        Assert.Contains("Code coverage: lines 50.0% (2/4)", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_run_that_ends_early_stops_the_tests()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        bool stopped = false;
        _cli.Coverage = async (_, token) =>
        {
            started.SetResult();
            try
            {
                await Task.Delay(Timeout.Infinite, token);
            }
            finally
            {
                stopped = true;
            }

            throw new InvalidOperationException("It was to be stopped.");
        };
        _cli.Module.Build = request =>
        {
            started.Task.Wait(TestContext.Current.CancellationToken);
            return new MutationBuildResult
            {
                ProjectName = "Shop",
                ProjectPath = request.ProjectPath,
                Language = "csharp",
                Mutants = [],
                Errors = ["CS1"],
                Timings = Timings(),
            };
        };

        (int exit, _, _) = await RunAsync();

        Assert.NotEqual(0, exit);
        Assert.True(stopped);
    }

    [Fact]
    public async Task In_a_solution_each_test_project_covers_what_it_references()
    {
        _cli.Host = _cli.Host with
        {
            BuildSolution = (_, _, _, _) => Task.FromResult((0, "")),
            BuiltTargetPath = (project, _, _) => Task.FromResult<string?>(CliSandbox.ApplicationOf(project)),
        };
        _cli.Write("src/Bills/Bills.csproj", "<Project />");
        _cli.WriteTestProject("Shop.Tests", "Shop", "Bills");
        _cli.WriteTestProject("Bills.Tests", "Bills");
        foreach (string dll in (string[])["Shop.Tests/bin/Shop", "Shop.Tests/bin/Bills", "Bills.Tests/bin/Bills"])
        {
            _cli.Write($"tests/{dll}.dll");
        }

        _cli.Write("Shop.slnx", """<Solution><Project Path="src/Bills/Bills.csproj" /><Project Path="src/Shop/Shop.csproj" /><Project Path="tests/Bills.Tests/Bills.Tests.csproj" /><Project Path="tests/Shop.Tests/Shop.Tests.csproj" /></Solution>""");
        _cli.Module.Build = request => Result(request, "csharp", Mutant(request.FirstMutantId));
        _cli.Coverage = (request, _) => Task.FromResult<IReadOnlyDictionary<string, CodeCoverage>>(Covered(request, request.Projects.Count == 2 ? 1 : 4));

        (_, string output, string error) = await _cli.RunAsync("--solution", "Shop.slnx", "--concurrency", "1", "--reporter", "json", "--keep-work");

        Assert.Equal("", error);
        _cli.CoverageRequests.ShouldAllBe(r => r.Tests.KeepWorkingDirectory);
        Assert.Equal(["Bills.dll", "Bills.dll Shop.dll"], _cli.CoverageRequests.Select(r => string.Join(' ', r.Projects.Select(p => p.AssemblyName).Order())).Order());
        // Shop: line 1; Bills: lines 1 and 4.
        Assert.Contains("\nCode coverage: lines 37.5% (3/8) · branches none · methods 50.0% (2/4)\n", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_json_summary_has_the_three_shares()
    {
        (_, string output, _) = await RunAsync("--format", "json");

        using JsonDocument summary = JsonDocument.Parse(output);
        JsonElement coverage = summary.RootElement.GetProperty("codeCoverage");
        Assert.Equal(25, coverage.GetProperty("lines").GetDouble());
        Assert.Equal(JsonValueKind.Null, coverage.GetProperty("branches").ValueKind);
        Assert.Equal(50, coverage.GetProperty("methods").GetDouble());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Its_folder_starts_empty_and_goes_when_nothing_is_left_in_it(bool leaves)
    {
        _cli.Write(".mutate/code-coverage/old.txt");
        bool old = true;
        _cli.Coverage = (request, _) =>
        {
            old = File.Exists(_cli.PathOf(".mutate", "code-coverage", "old.txt"));
            Directory.CreateDirectory(leaves ? request.Tests.WorkingDirectory : Path.GetDirectoryName(request.Tests.WorkingDirectory)!);
            return Task.FromResult<IReadOnlyDictionary<string, CodeCoverage>>(Covered(request, 1));
        };

        (int exit, _, string error) = await RunAsync();

        Assert.Multiple(
            () => (exit, error).ShouldBe((0, "")),
            () => old.ShouldBeFalse(),
            () => Directory.Exists(_cli.PathOf(".mutate", "code-coverage")).ShouldBe(leaves));
    }

    private Task<CodeCoverageRun?> StartAsync(int concurrency, params (string, IReadOnlyList<string>)[] tests)
    {
        CliApp.RunOptions options = CliApp.ParseRunOptions(CommandLine.Parse(["--concurrency", $"{concurrency}"]), new MutateConfig(), _cli.Root, out _)!;
        return Task.FromResult(CodeCoverageRun.Start(tests, new CodeCoverageRun.Settings(options, ArchitectureTestSelection.Find([], null), KeepWork: false), _cli.Host, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Half_as_many_tests_run_at_once_as_for_the_mutants()
    {
        int running = 0, most = 0;
        var two = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _cli.Coverage = async (request, token) =>
        {
            int now = Interlocked.Increment(ref running);
            most = Math.Max(most, now);
            if (now == 2)
            {
                two.TrySetResult();
            }

            await two.Task.WaitAsync(TimeSpan.FromSeconds(10), token);
            await Task.Delay(100, token);
            Interlocked.Decrement(ref running);
            return Covered(request, 1);
        };
        string[] project = ["Shop.csproj"];

        await using CodeCoverageRun? run = await StartAsync(4, ("A.dll", project), ("B.dll", project), ("None.dll", []), ("C.dll", project), ("D.dll", project));
        await run!.ResultAsync(new StepReporter(TextWriter.Null, false, _cli.Time), "", TestContext.Current.CancellationToken);

        Assert.Multiple(
            () => most.ShouldBe(2),
            // Tests without a project have nothing to cover.
            () => _cli.CoverageRequests.Select(r => r.Tests.TestApplicationPath).Order().ShouldBe(["A.dll", "B.dll", "C.dll", "D.dll"]));
    }

    [Fact]
    public async Task Stopping_it_waits_until_the_tests_have_ended()
    {
        bool ended = false;
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _cli.Coverage = async (_, token) =>
        {
            started.SetResult();
            try
            {
                await Task.Delay(Timeout.Infinite, token);
            }
            finally
            {
                await Task.Delay(300, CancellationToken.None);
                ended = true;
            }

            throw new InvalidOperationException("It was to be stopped.");
        };
        CodeCoverageRun? run = await StartAsync(1, ("A.dll", ["Shop.csproj"]));
        await started.Task.WaitAsync(TestContext.Current.CancellationToken);

        await Should.NotThrowAsync(() => run!.DisposeAsync().AsTask());

        ended.ShouldBeTrue();
    }
}
