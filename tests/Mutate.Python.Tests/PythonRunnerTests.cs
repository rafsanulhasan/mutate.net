using MutateNet.Core;
using MutateNet.Testing;

namespace MutateNet.Python.Tests;

/// <summary>
/// End to end on tests/fixtures/python-calculator: mutate-py-core places the mutants, Python compiles them and pytest
/// runs them through mutate.net's plugin. Skipped when the engine, Python or pytest is missing.
/// </summary>
public sealed class PythonRunnerTests : IDisposable
{
    private readonly string _output = Path.Combine(Path.GetTempPath(), "mutate-python-tests", Guid.NewGuid().ToString("n"));

    public void Dispose()
    {
        try
        {
            TestFolder.Delete(_output);
        }
        catch (IOException)
        {
            // A worker may still hold a file for a moment; the folder is in the temp folder anyway.
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private async Task<(PythonLanguageModule Module, MutationBuildResult Result)> BuildAsync(string projectDirectory)
    {
        PythonEngine engine;
        try
        {
            engine = PythonEngine.Locate(projectDirectory);
        }
        catch (InvalidOperationException ex)
        {
            Assert.Skip(ex.Message);
            throw;
        }

        var module = new PythonLanguageModule(engine);
        MutationBuildResult result = await module.BuildAsync(
            new MutationBuildRequest(Path.Combine(projectDirectory, "pyproject.toml"), Path.Combine(_output, "out"), MutationFilter.All),
            TestContext.Current.CancellationToken);
        if (result.Errors.Any(e => e.StartsWith("pytest is not installed", StringComparison.Ordinal)))
        {
            Assert.Skip(result.Errors[0]);
        }

        Assert.Empty(result.Errors);
        return (module, result);
    }

    private PythonTestRunner Runner(PythonLanguageModule module, PythonCoverageMode mode = PythonCoverageMode.Switch) => new(new PythonTestRunnerOptions
    {
        Engine = module.Engine,
        SandboxDirectory = module.SandboxDirectory!,
        RuntimeDirectory = module.RuntimeDirectory!,
        CoverageFile = Path.Combine(_output, mode == PythonCoverageMode.Switch ? "coverage.json" : "coverage-monitoring.json"),
        Concurrency = 2,
        CoverageMode = mode,
        ProjectRoot = module.ProjectRoot,
        MutantMapFile = module.MutantMapFile,
    });

    private static void SkipWithoutMonitoring(PythonTestRunner runner)
    {
        if (runner.CoverageModeUsed != PythonCoverageMode.Monitoring)
        {
            Assert.Skip("This Python has no sys.monitoring (3.12+).");
        }
    }

    [Fact]
    public async Task Monitoring_coverage_finds_the_same_tests_as_the_switches()
    {
        (PythonLanguageModule module, MutationBuildResult result) = await BuildAsync(Sample());
        CancellationToken token = TestContext.Current.CancellationToken;
        await using PythonTestRunner switches = Runner(module);
        CoverageResult exact = await switches.RunCoveragePassAsync(token);
        await using PythonTestRunner monitoring = Runner(module, PythonCoverageMode.Monitoring);
        CoverageResult lines = await monitoring.RunCoveragePassAsync(token);
        SkipWithoutMonitoring(monitoring);

        Assert.Equal(exact.Tests.Select(t => t.TestId).Order(), lines.Tests.Select(t => t.TestId).Order());
        Assert.All(lines.Tests, t => Assert.True(t.Passed, t.DisplayName));
        Mutant minus = result.Mutants.First(m => m.ReplacementText == "a - b");
        Assert.Equal("tests/test_core.py::test_add", Assert.Single(lines.Tests, t => t.CoveredMutantIds.Contains(minus.Id)).TestId);
        // A test's fingerprint is its file's text, so cached and incremental verdicts can be reused.
        Assert.All(exact.Tests.Concat(lines.Tests), t => Assert.NotNull(t.Fingerprint));
        Assert.Equal(
            exact.Tests.Select(t => (t.TestId, t.Fingerprint)).Order(),
            lines.Tests.Select(t => (t.TestId, t.Fingerprint)).Order());
        Mutant negate = result.Mutants.First(m => m.OriginalText == "-value");
        Assert.DoesNotContain(lines.Tests, t => t.CoveredMutantIds.Contains(negate.Id));

        // Per line, never less than the switches see: every test the switches list for a mutant is listed again.
        foreach (TestCoverage test in exact.Tests)
        {
            TestCoverage same = lines.Tests.Single(t => t.TestId == test.TestId);
            Assert.Empty(test.CoveredMutantIds.Except(same.CoveredMutantIds));
        }

        Assert.True(monitoring.SwitchOverhead >= 1.0);
        MutantRunResult killed = await monitoring.RunMutantAsync(minus.Id, [.. lines.Tests.Select(t => t.TestId)], TimeSpan.FromSeconds(60), freshHost: false, token);
        Assert.Equal(MutantStatus.Killed, killed.Status);
    }

    [Fact]
    public async Task Monitoring_counts_a_multi_line_statement_as_reached_from_any_of_its_lines()
    {
        string project = Path.Combine(_output, "table");
        Directory.CreateDirectory(Path.Combine(project, "tests"));
        CancellationToken token = TestContext.Current.CancellationToken;
        await File.WriteAllTextAsync(Path.Combine(project, "pyproject.toml"), "[project]\nname = \"table\"\n\n[tool.pytest.ini_options]\npythonpath = [\".\"]\n", token);
        await File.WriteAllTextAsync(Path.Combine(project, "table.py"), "PAIRS = [\n    (1, 2),\n    (3, 4),\n]\n\n\ndef second(index):\n    return PAIRS[index][1]\n", token);
        await File.WriteAllTextAsync(Path.Combine(project, "tests", "test_table.py"), "from table import second\n\n\ndef test_second():\n    assert second(1) == 4\n", token);

        (PythonLanguageModule module, MutationBuildResult result) = await BuildAsync(project);
        await using PythonTestRunner runner = Runner(module, PythonCoverageMode.Monitoring);
        CoverageResult coverage = await runner.RunCoveragePassAsync(token);
        SkipWithoutMonitoring(runner);

        // Python reports the folded list on its first line only; the mutant on line 3 still counts as reached on import.
        Mutant four = result.Mutants.First(m => m.OriginalText == "4" && m.Location.StartLine == 3);
        Assert.Contains(four.Id, coverage.StaticMutantIds);
        Mutant index = result.Mutants.First(m => m.FilePath == "table.py" && m.Location.StartLine == 8);
        Assert.Contains(coverage.Tests, t => t.CoveredMutantIds.Contains(index.Id));
    }

    [Fact]
    public async Task Finds_the_samples_mutants()
    {
        (_, MutationBuildResult result) = await BuildAsync(Sample());

        Assert.Equal("python", result.Language);
        Assert.Equal("calculator", result.ProjectName);
        Assert.Equal(76, result.Mutants.Count);
        Assert.All(result.Mutants, m => Assert.Equal(MutantStatus.Pending, m.Status));
        Assert.Contains(result.Mutants, m => m.FilePath == "calculator/core.py" && m.OriginalText == "a + b" && m.ReplacementText == "a - b" && m.Location.StartLine == 5);
        Assert.Contains(result.Mutants, m => m.MutatorId == "number.increment" && m.ReplacementText == "case 1:");
        Assert.DoesNotContain(result.Mutants, m => m.FilePath == "calculator/__init__.py");
    }

    [Fact]
    public async Task Runs_mutants_against_the_tests()
    {
        (PythonLanguageModule module, MutationBuildResult result) = await BuildAsync(Sample());
        await using PythonTestRunner runner = Runner(module);
        CancellationToken token = TestContext.Current.CancellationToken;

        CoverageResult coverage = await runner.RunCoveragePassAsync(token);

        Assert.Equal(9, coverage.Tests.Count);
        Assert.All(coverage.Tests, t => Assert.True(t.Passed, t.DisplayName));
        Mutant minus = result.Mutants.First(m => m.ReplacementText == "a - b");
        TestCoverage add = Assert.Single(coverage.Tests, t => t.CoveredMutantIds.Contains(minus.Id));
        Assert.Equal("tests/test_core.py::test_add", add.TestId);
        Mutant negate = result.Mutants.First(m => m.OriginalText == "-value");
        Assert.DoesNotContain(coverage.Tests, t => t.CoveredMutantIds.Contains(negate.Id));

        string[] all = [.. coverage.Tests.Select(t => t.TestId)];
        MutantRunResult killed = await runner.RunMutantAsync(minus.Id, all, TimeSpan.FromSeconds(60), freshHost: false, token);
        Assert.Equal(MutantStatus.Killed, killed.Status);
        Assert.Equal("tests/test_core.py::test_add", killed.KillingTestId);

        Mutant boundary = result.Mutants.First(m => m.MutatorId == "rel.gt-to-ge" && m.FilePath == "calculator/core.py");
        Assert.Equal(MutantStatus.Survived, (await runner.RunMutantAsync(boundary.Id, all, TimeSpan.FromSeconds(60), freshHost: false, token)).Status);

        // The same worker runs the next mutant with the switch moved on.
        Assert.Equal(MutantStatus.Killed, (await runner.RunMutantAsync(minus.Id, all, TimeSpan.FromSeconds(60), freshHost: false, token)).Status);
        MutantRunResult fresh = await runner.RunMutantAsync(minus.Id, all, TimeSpan.FromSeconds(60), freshHost: true, token);
        Assert.Equal(MutantStatus.Killed, fresh.Status);
        Assert.Equal("tests/test_core.py::test_add", fresh.KillingTestId);
    }

    [Theory]
    [InlineData(PythonCoverageMode.Switch)]
    [InlineData(PythonCoverageMode.Monitoring)]
    public async Task An_endless_loop_stops_at_its_hit_limit_and_the_worker_stays_warm(PythonCoverageMode mode)
    {
        (PythonLanguageModule module, MutationBuildResult result) = await BuildAsync(Sample());
        await using PythonTestRunner runner = Runner(module, mode);
        CancellationToken token = TestContext.Current.CancellationToken;
        CoverageResult coverage = await runner.RunCoveragePassAsync(token);
        Mutant endless = result.Mutants.First(m => m.ReplacementText == "i -= 1");
        TestCoverage power = Assert.Single(coverage.Tests, t => t.CoveredMutantIds.Contains(endless.Id));
        Assert.Equal("tests/test_core.py::test_power", power.TestId);
        // Ten iterations, counted by the switches: in the coverage pass, or (monitoring) when the workers time the tests.
        Assert.Equal(10, power.HitCounts![power.CoveredMutantIds.ToList().IndexOf(endless.Id)]);
        int started = runner.ProcessesStarted;

        MutantRunResult loop = await runner.RunMutantAsync(endless.Id, [power.TestId], TimeSpan.FromMinutes(1), freshHost: false, hitLimit: 1000, token);
        Mutant minus = result.Mutants.First(m => m.ReplacementText == "a - b");
        MutantRunResult after = await runner.RunMutantAsync(minus.Id, ["tests/test_core.py::test_add"], TimeSpan.FromSeconds(60), freshHost: false, hitLimit: 1000, token);
        MutantRunResult fresh = await runner.RunMutantAsync(endless.Id, [power.TestId], TimeSpan.FromMinutes(1), freshHost: true, hitLimit: 1000, token);

        Assert.Equal(MutantStatus.HitLimit, loop.Status);
        Assert.StartsWith("Hit limit reached", loop.Reason, StringComparison.Ordinal);
        Assert.True(loop.Duration < TimeSpan.FromSeconds(30), $"took {loop.Duration}");
        Assert.Equal(MutantStatus.Killed, after.Status);
        Assert.Equal(MutantStatus.HitLimit, fresh.Status);
        Assert.StartsWith("Hit limit reached", fresh.Reason, StringComparison.Ordinal);
        // The worker that stopped the loop ran the next mutant too (only the fresh run started a process).
        Assert.Equal(started + 1 + (mode == PythonCoverageMode.Switch ? 1 : 0), runner.ProcessesStarted);
    }

    [Fact]
    public async Task Runs_import_time_mutants_in_a_fresh_process()
    {
        string project = Path.Combine(_output, "project");
        Directory.CreateDirectory(Path.Combine(project, "tests"));
        CancellationToken token = TestContext.Current.CancellationToken;
        await File.WriteAllTextAsync(Path.Combine(project, "pyproject.toml"), "[project]\nname = \"limits\"\n\n[tool.pytest.ini_options]\npythonpath = [\".\"]\n", token);
        await File.WriteAllTextAsync(Path.Combine(project, "limits.py"), "LIMIT = 10\n\n\ndef over(value):\n    return value > LIMIT\n", token);
        await File.WriteAllTextAsync(Path.Combine(project, "tests", "test_limits.py"), "from limits import LIMIT, over\n\n\ndef test_limit():\n    assert LIMIT == 10\n    assert over(11)\n", token);

        (PythonLanguageModule module, MutationBuildResult result) = await BuildAsync(project);
        await using PythonTestRunner runner = Runner(module);
        CoverageResult coverage = await runner.RunCoveragePassAsync(token);

        Mutant limit = result.Mutants.First(m => m.MutatorId == "number.increment" && m.OriginalText == "10");
        Assert.True(limit.RunsOncePerProcess);
        Assert.Contains(limit.Id, coverage.StaticMutantIds);
        MutantRunResult run = await runner.RunMutantAsync(limit.Id, [.. coverage.Tests.Select(t => t.TestId)], TimeSpan.FromSeconds(60), freshHost: false, token);
        Assert.Equal(MutantStatus.Killed, run.Status);
    }

    [Theory]
    [InlineData(PythonCoverageMode.Switch)]
    [InlineData(PythonCoverageMode.Monitoring)]
    public async Task An_endless_loop_on_import_stops_at_its_hit_limit(PythonCoverageMode mode)
    {
        string project = Path.Combine(_output, "project");
        Directory.CreateDirectory(Path.Combine(project, "tests"));
        CancellationToken token = TestContext.Current.CancellationToken;
        await File.WriteAllTextAsync(Path.Combine(project, "pyproject.toml"), "[project]\nname = \"table\"\n\n[tool.pytest.ini_options]\npythonpath = [\".\"]\n", token);
        await File.WriteAllTextAsync(Path.Combine(project, "table.py"), "def count(n):\n    i = 0\n    while i < n:\n        i += 1\n    return i\n\n\nSIZE = count(20)\n", token);
        await File.WriteAllTextAsync(Path.Combine(project, "tests", "test_table.py"), "from table import SIZE\n\n\ndef test_size():\n    assert SIZE == 20\n", token);
        (PythonLanguageModule module, MutationBuildResult result) = await BuildAsync(project);
        await using PythonTestRunner runner = Runner(module, mode);

        CoverageResult coverage = await runner.RunCoveragePassAsync(token);
        Mutant endless = result.Mutants.First(m => m.ReplacementText == "i -= 1");
        int index = coverage.StaticMutantIds.ToList().IndexOf(endless.Id);
        Assert.NotEqual(-1, index);
        Assert.Equal(20, coverage.StaticHitCounts![index]);

        MutantRunResult loop = await runner.RunMutantAsync(endless.Id, [.. coverage.Tests.Select(t => t.TestId)], TimeSpan.FromMinutes(1), freshHost: true, hitLimit: 2000, token);

        Assert.Equal(MutantStatus.HitLimit, loop.Status);
        Assert.StartsWith("Hit limit reached", loop.Reason, StringComparison.Ordinal);
        Assert.True(loop.Duration < TimeSpan.FromSeconds(30), $"took {loop.Duration}");
    }

    [Fact]
    public async Task An_await_that_never_completes_and_a_deadlock_end_at_the_time_limit()
    {
        string project = Path.Combine(_output, "project");
        Directory.CreateDirectory(Path.Combine(project, "tests"));
        CancellationToken token = TestContext.Current.CancellationToken;
        await File.WriteAllTextAsync(Path.Combine(project, "pyproject.toml"), "[project]\nname = \"gate\"\n\n[tool.pytest.ini_options]\npythonpath = [\".\"]\n", token);
        await File.WriteAllTextAsync(Path.Combine(project, "gate.py"), """
            import asyncio
            import threading


            async def wait(done):
                event = asyncio.Event()
                if done > 0:
                    event.set()
                await event.wait()
                return 1


            def enter(free):
                gate = threading.Semaphore(free + 1)
                gate.acquire()
                return 1


            def add(a, b):
                return a + b
            """, token);
        await File.WriteAllTextAsync(Path.Combine(project, "tests", "test_gate.py"), """
            import asyncio

            import gate


            def test_wait():
                assert asyncio.run(gate.wait(1)) == 1


            def test_enter():
                assert gate.enter(1) == 1


            def test_add():
                assert gate.add(1, 2) == 3
            """, token);
        (PythonLanguageModule module, MutationBuildResult result) = await BuildAsync(project);
        await using PythonTestRunner runner = Runner(module);
        await runner.RunCoveragePassAsync(token);

        MutantRunResult awaits = await RunAsync("done > 0", "done <= 0", "test_wait", 3);
        MutantRunResult waits = await RunAsync("free + 1", "free - 1", "test_enter", 3);
        MutantRunResult next = await RunAsync("a + b", "a - b", "test_add", 60);

        Assert.Equal((MutantStatus.Timeout, null), (awaits.Status, awaits.Reason));
        Assert.Equal((MutantStatus.Timeout, null), (waits.Status, waits.Reason));
        Assert.Equal(MutantStatus.Killed, next.Status);

        Task<MutantRunResult> RunAsync(string original, string replacement, string test, int seconds) => runner.RunMutantAsync(
            result.Mutants.First(m => m.OriginalText == original && m.ReplacementText == replacement).Id, [$"tests/test_gate.py::{test}"], TimeSpan.FromSeconds(seconds), freshHost: false, hitLimit: 1000, token);
    }

    [Fact]
    public async Task Ignore_static_leaves_import_time_mutants_untested()
    {
        string project = Path.Combine(_output, "ignored");
        Directory.CreateDirectory(Path.Combine(project, "tests"));
        CancellationToken token = TestContext.Current.CancellationToken;
        await File.WriteAllTextAsync(Path.Combine(project, "pyproject.toml"), "[project]\nname = \"limits\"\n\n[tool.pytest.ini_options]\npythonpath = [\".\"]\n", token);
        await File.WriteAllTextAsync(Path.Combine(project, "limits.py"), "LIMIT = 10\n\n\ndef over(value):\n    return value > LIMIT\n", token);
        await File.WriteAllTextAsync(Path.Combine(project, "tests", "test_limits.py"), "from limits import LIMIT, over\n\n\ndef test_limit():\n    assert LIMIT == 10\n    assert over(11)\n", token);

        (PythonLanguageModule module, MutationBuildResult result) = await BuildAsync(project);
        await using PythonTestRunner runner = Runner(module);
        SchedulerResult testing = await MutantScheduler.RunAsync(result.Mutants, runner, new SchedulerOptions { IgnoreStatic = true }, null, token);

        Mutant limit = result.Mutants.First(m => m.MutatorId == "number.increment" && m.OriginalText == "10");
        Assert.True(limit.Static);
        Assert.Equal((MutantStatus.Ignored, SchedulerOptions.IgnoredStaticReason), (limit.Status, limit.StatusReason));
        Assert.All(result.Mutants.Where(m => m.Static), m => Assert.Equal(MutantStatus.Ignored, m.Status));
        Assert.Contains(result.Mutants, m => !m.Static && m.Status == MutantStatus.Killed);
        Assert.Equal(result.Mutants.Count(m => m.Static), testing.StaticIgnored);
    }

    [Fact]
    public void Blames_the_mutant_a_syntax_error_points_into()
    {
        string sandbox = Path.Combine(_output, "blame");
        Directory.CreateDirectory(sandbox);
        File.WriteAllText(Path.Combine(sandbox, "m.py"), "x = 1\ny = ((é) if __mutate__(4) else (2))\n");
        var placed = new Dictionary<string, List<(int Id, int Start, int End)>> { ["m.py"] = [(4, 11, 35)] };

        Dictionary<int, string> blamed = PythonLanguageModule.Blame([new CompileError("m.py", 2, 8, "invalid syntax")], placed, sandbox);

        Assert.Equal("m.py:2:8: invalid syntax", Assert.Single(blamed).Value);
    }

    private static string Sample()
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "mutate.net.slnx")))
            {
                return Path.Combine(directory.FullName, "tests", "fixtures", "python-calculator");
            }
        }

        throw new InvalidOperationException("Repository root not found.");
    }

    [Theory]
    [InlineData("tests/test_core.py::test_add", "tests/test_core.py")]
    [InlineData("tests/test_core.py::TestCalc::test_add[1-2]", "tests/test_core.py")]
    [InlineData("test_x.py", "test_x.py")]
    public void Finds_the_file_of_a_node_id(string nodeId, string file)
    {
        Assert.Equal(file, PythonTestRunner.TestFile(nodeId));
    }
}
