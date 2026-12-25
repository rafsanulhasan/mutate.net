using System.Diagnostics;
using System.Text.Json;
using MutateNet.Core;
using MutateNet.Testing;

namespace MutateNet.Python.Tests;

/// <summary><see cref="PythonTestRunner"/> with a fake Python that answers as pytest with mutate.net's plugin does.</summary>
public sealed class PythonTestRunnerTests : IDisposable
{
    private const string Ready = "@@mutate {\"ready\":3}\n";
    private const string Survived = "@@mutate {\"killed\":false,\"test\":null,\"hitLimit\":false}\n";
    private const string TestA = "tests/test_a.py::test_one";
    private const string TestB = "tests/test_a.py::test_two";
    private const string TestC = "tests/test_c.py::test_three";
    private static readonly TimeSpan s_long = TimeSpan.FromMinutes(1);

    /// <summary>What the plugin writes with the switches counted.</summary>
    private static readonly string s_counted = JsonSerializer.Serialize(new
    {
        tests = new object[]
        {
            new { id = TestA, passed = true, duration = 0.25, hits = new[] { 3, 5 }, counts = new[] { 4, 1 } },
            new { id = TestB, passed = false, duration = 0.5, hits = Array.Empty<int>(), counts = Array.Empty<int>() },
            new { id = TestC, passed = true, duration = 1.0, hits = new[] { 3 }, counts = new[] { 2 } },
        },
        @static = new[] { 8 },
        staticCounts = new[] { 6 },
    });

    private readonly string _root = Directory.CreateTempSubdirectory("mutate-python-runner-").FullName;
    private readonly FakeCommand _python = new();

    private string Sandbox => Path.Combine(_root, "out", "python", "src");

    private string Plain => Path.Combine(_root, "out", "python", "plain");

    private string CoverageFile => Path.Combine(_root, "coverage.json");

    public PythonTestRunnerTests()
    {
        Directory.CreateDirectory(Path.Combine(Sandbox, "tests"));
        File.WriteAllText(Path.Combine(Sandbox, "tests", "test_a.py"), "a = 1\n");
        Python(s_counted, new FakeReply { Output = Survived });
    }

    public void Dispose()
    {
        _python.Dispose();
        Directory.Delete(_root, recursive: true);
    }

    private static FakeAnswer Worker(params FakeReply[] replies) => new() { WhenVariable = "MUTATE_WORKER=1", Output = "collecting\n" + Ready, Replies = replies };

    private static FakeAnswer Covers(string json, int exitCode = 0) => new() { FileVariable = "MUTATE_COVERAGE", FileText = json, ExitCode = exitCode };

    /// <summary>Workers give these replies, a fresh process passes, and anything else is the coverage pass.</summary>
    private void Python(string coverage, params FakeReply[] replies) =>
        _python.Answer(new FakeAnswer { WhenArgument = "-c" }, Worker(replies), new FakeAnswer { WhenArgument = "-x" }, Covers(coverage, exitCode: 1));

    private PythonTestRunnerOptions Options(PythonCoverageMode mode = PythonCoverageMode.Switch, int concurrency = 2, double timeoutFactor = 2) => new()
    {
        Engine = new PythonEngine("core", _python.FilePath),
        SandboxDirectory = Sandbox,
        RuntimeDirectory = Path.Combine(_root, "runtime"),
        CoverageFile = CoverageFile,
        CoverageMode = mode,
        Concurrency = concurrency,
        TimeoutFactor = timeoutFactor,
        ProjectRoot = Path.Combine(_root, "project"),
        MutantMapFile = Path.Combine(_root, "map.json"),
        CalibrationTimeout = s_long,
    };

    private async Task<PythonTestRunner> CoveredAsync(PythonTestRunnerOptions? options = null)
    {
        var runner = new PythonTestRunner(options ?? Options());
        await runner.RunCoveragePassAsync(TestContext.Current.CancellationToken);
        return runner;
    }

    private static Task<MutantRunResult> RunAsync(PythonTestRunner runner, int mutant = 3, string[]? tests = null, TimeSpan? timeout = null, bool freshHost = false, int hitLimit = 0) =>
        runner.RunMutantAsync(mutant, tests ?? [TestA], timeout ?? s_long, freshHost, hitLimit, TestContext.Current.CancellationToken);

    private FakeCall[] Workers => [.. _python.Starts.Where(c => c.Variables.ContainsKey("MUTATE_WORKER"))];

    private static readonly string[] s_pytest = ["-m", "pytest", "-p", "__mutate_plugin__", "-p", "no:cacheprovider", "-q", "--no-header"];

    [Fact]
    public void Options_are_required_and_have_defaults()
    {
        Assert.Throws<ArgumentNullException>("options", () => new PythonTestRunner(null!));
        var defaults = new PythonTestRunnerOptions { Engine = new PythonEngine("core", "python"), SandboxDirectory = "", RuntimeDirectory = "", CoverageFile = "" };
        Assert.Equal(Platform.HalfTheCores(Environment.ProcessorCount), defaults.Concurrency);
        Assert.Equal((TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(2)), (defaults.StartTimeout, defaults.CalibrationTimeout));
        Assert.Equal((PythonCoverageMode.Switch, 1.5), (defaults.CoverageMode, defaults.TimeoutFactor));
        var runner = new PythonTestRunner(defaults);
        Assert.Equal((0, 1.0, PythonCoverageMode.Switch), (runner.ProcessesStarted, runner.SwitchOverhead, runner.CoverageModeUsed));
    }

    [Fact]
    public async Task The_coverage_pass_reads_what_the_plugin_counted()
    {
        await using var runner = new PythonTestRunner(Options());

        CoverageResult coverage = await runner.RunCoveragePassAsync(TestContext.Current.CancellationToken);

        Assert.Equal([TestA, TestB, TestC], coverage.Tests.Select(t => t.TestId));
        Assert.Equal([TestA, TestB, TestC], coverage.Tests.Select(t => t.DisplayName));
        Assert.Equal([true, false, true], coverage.Tests.Select(t => t.Passed));
        Assert.Equal([0.25, 0.5, 1.0], coverage.Tests.Select(t => t.Duration.TotalSeconds));
        Assert.Equal([3, 5], coverage.Tests[0].CoveredMutantIds);
        Assert.Equal([4, 1], coverage.Tests[0].HitCounts!);
        // The hash of the test file, or null without one.
        string fingerprint = ResultCache.HashText("a = 1\n");
        Assert.Equal([fingerprint, fingerprint, null], coverage.Tests.Select(t => t.Fingerprint));
        Assert.Equal([8], coverage.StaticMutantIds);
        Assert.Equal([6], coverage.StaticHitCounts!);
        Assert.Equal((1, PythonCoverageMode.Switch), (runner.ProcessesStarted, runner.CoverageModeUsed));

        FakeCall call = Assert.Single(_python.Calls);
        Assert.Equal(s_pytest, call.Arguments);
        Assert.Equal(CoverageFile, call.Variables["MUTATE_COVERAGE"]);
        Assert.False(call.Variables.ContainsKey("MUTATE_COVERAGE_MODE"));
        Assert.StartsWith(Path.Combine(_root, "runtime") + Path.PathSeparator + Sandbox, call.Variables["PYTHONPATH"], StringComparison.Ordinal);
        Assert.EndsWith(Path.Combine("python", "src"), call.Directory, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_test_file_that_cannot_be_read_has_no_fingerprint()
    {
        using var locked = new FileStream(Path.Combine(Sandbox, "tests", "test_a.py"), FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        await using var runner = new PythonTestRunner(Options());

        CoverageResult coverage = await runner.RunCoveragePassAsync(TestContext.Current.CancellationToken);

        Assert.All(coverage.Tests, t => Assert.Null(t.Fingerprint));
    }

    [Fact]
    public async Task Coverage_of_an_earlier_run_is_not_used()
    {
        File.WriteAllText(CoverageFile, s_counted);
        _python.Answer(new FakeAnswer { Output = "\nno tests" });
        await using var runner = new PythonTestRunner(Options());

        PythonRunFailedException error = await Assert.ThrowsAsync<PythonRunFailedException>(() => runner.RunCoveragePassAsync(TestContext.Current.CancellationToken));

        Assert.Equal("pytest could not run the tests (exit code 0): no tests", error.Message);
    }

    [Theory]
    [InlineData(3000, false)]
    [InlineData(3001, true)]
    public async Task A_broken_pytest_shows_the_end_of_its_output(int length, bool cut)
    {
        string text = "START" + new string('x', length - 8) + "END";
        FakeAnswer answer = Covers(s_counted, exitCode: 2);
        (answer.Output, answer.Error) = (" " + text[..^3], text[^3..] + "\n");
        _python.Answer(answer);
        await using var runner = new PythonTestRunner(Options());

        PythonRunFailedException error = await Assert.ThrowsAsync<PythonRunFailedException>(() => runner.RunCoveragePassAsync(TestContext.Current.CancellationToken));

        Assert.Equal("pytest could not run the tests (exit code 2): " + (cut ? "..." + text[1..] : text), error.Message);
    }

    private static string Lines(params (string Id, bool Passed, double Duration, int[] Hits)[] tests) => JsonSerializer.Serialize(new
    {
        tests = tests.Select(t => new { id = t.Id, passed = t.Passed, duration = t.Duration, hits = t.Hits }),
        @static = new[] { 8, 9 },
    });

    private static FakeReply Calibration(string test, string counts, string times) => new()
    {
        WhenInput = test + "\"],\"times\":true",
        Output = $"@@mutate {{\"killed\":false,\"test\":null,\"hitLimit\":false,\"counts\":{counts},\"times\":{times}}}\n",
    };

    private FakeReply[] UseMonitoring()
    {
        Directory.CreateDirectory(Path.Combine(_root, "project", "tests"));
        File.WriteAllText(Path.Combine(_root, "project", "tests", "test_a.py"), "plain\n");
        FakeReply[] replies =
        [
            Calibration(TestB, $"{{\"{TestC}\":{{\"3\":7,\"4\":9999999999}},\"{TestB}\":{{}}}}", $"{{\"{TestC}\":4.0,\"{TestB}\":0.1}}"),
            Calibration(TestA, $"{{\"{TestA}\":{{\"5\":2}}}}", $"{{\"{TestA}\":0.9}}"),
            new FakeReply { Output = Survived },
        ];
        FakeAnswer importing = Worker(replies);
        importing.WhenVariable = "MUTATE_COUNT_IMPORT=1";
        importing.Output = "@@mutate {\"ready\":3,\"counts\":{\"9\":12}}\n";
        string lines = Lines((TestA, true, 0.5, [3, 5]), (TestB, true, 0.25, [3]), (TestC, true, 1.0, [3, 4]), ("tests/test_a.py::test_bad", false, 3.0, [3]));
        _python.Answer(new FakeAnswer { WhenArgument = "-c" }, importing, Worker(replies), new FakeAnswer { WhenArgument = "-x" }, Covers(lines, exitCode: 1));
        return replies;
    }

    [Fact]
    public async Task Monitoring_covers_a_plain_copy_and_counts_and_times_the_switches_in_workers()
    {
        UseMonitoring();
        Directory.CreateDirectory(Path.Combine(Plain, "old"));
        await using var runner = new PythonTestRunner(Options(PythonCoverageMode.Monitoring));

        CoverageResult coverage = await runner.RunCoveragePassAsync(TestContext.Current.CancellationToken);

        Assert.Equal(PythonCoverageMode.Monitoring, runner.CoverageModeUsed);
        Assert.False(Directory.Exists(Path.Combine(Plain, "old")));
        FakeCall[] calls = [.. _python.Starts];
        Assert.Equal(["-c", "import sys; sys.exit(0 if hasattr(sys, 'monitoring') else 3)"], calls[0].Arguments);
        Assert.EndsWith(Path.Combine("python", "src"), calls[0].Directory, StringComparison.Ordinal);
        Assert.Equal(s_pytest, calls[1].Arguments);
        Assert.EndsWith(Path.Combine("python", "plain"), calls[1].Directory, StringComparison.Ordinal);
        Assert.Equal(
            ("monitoring", Path.Combine(_root, "map.json"), Plain, CoverageFile),
            (calls[1].Variables["MUTATE_COVERAGE_MODE"], calls[1].Variables["MUTATE_MAP"], calls[1].Variables["MUTATE_ROOT"], calls[1].Variables["MUTATE_COVERAGE"]));
        Assert.StartsWith(Path.Combine(_root, "runtime") + Path.PathSeparator + Plain, calls[1].Variables["PYTHONPATH"], StringComparison.Ordinal);
        Assert.All(coverage.Tests.Where(t => t.TestId != TestC), t => Assert.Equal(ResultCache.HashText("plain\n"), t.Fingerprint));

        // The passing tests, slowest first, dealt out to the workers in turn; the first counts what runs on import.
        Assert.Equal(3, runner.ProcessesStarted);
        Assert.Equal(
            [$$"""{"mutant":-1,"tests":["{{TestA}}"],"times":true,"counts":true}""", $$"""{"mutant":-1,"tests":["{{TestC}}","{{TestB}}"],"times":true,"counts":true}"""],
            _python.Inputs.Order(StringComparer.Ordinal));
        Assert.Equal(2, Workers.Length);
        Assert.Single(Workers, w => w.Variables.ContainsKey("MUTATE_COUNT_IMPORT"));
        Assert.All(Workers, w => Assert.Equal(s_pytest, w.Arguments));
        Assert.All(Workers, w => Assert.EndsWith(Path.Combine("python", "src"), w.Directory, StringComparison.Ordinal));

        // A mutant on a reached line whose switch was not reached counts 0; a test that failed was not counted.
        Assert.Equal([0, 2], coverage.Tests[0].HitCounts!);
        Assert.Equal([0], coverage.Tests[1].HitCounts!);
        Assert.Equal([7, int.MaxValue], coverage.Tests[2].HitCounts!);
        Assert.Null(coverage.Tests[3].HitCounts);
        Assert.Equal([8, 9], coverage.StaticMutantIds);
        Assert.Equal([0, 12], coverage.StaticHitCounts!);
        // 5 seconds with the switches, 1.75 without.
        Assert.Equal(5.0 / 1.75, runner.SwitchOverhead, 6);
    }

    [Theory]
    [InlineData(new[] { TestA }, 0.24)] // a tenth of 0.4 seconds more
    [InlineData(new[] { TestA, TestC }, 0.54)] // and of 3 more
    [InlineData(new[] { TestB }, 0.2)] // faster with the switches
    [InlineData(new[] { "tests/test_a.py::test_bad" }, 0.2 + (0.1 * 3 * ((5.0 / 1.75) - 1)))] // not timed: the average slowdown
    [InlineData(new[] { "unknown" }, 0.2)]
    public async Task Time_limits_grow_by_what_the_switches_cost(string[] tests, double seconds)
    {
        FakeReply[] replies = UseMonitoring();
        await using PythonTestRunner runner = await CoveredAsync(Options(PythonCoverageMode.Monitoring, timeoutFactor: 0.1));
        replies[^1].DelayMilliseconds = 60_000;
        _python.Answer(new FakeAnswer { DelayMilliseconds = 60_000 });

        MutantRunResult result = await RunAsync(runner, tests: tests, timeout: TimeSpan.FromSeconds(0.2), freshHost: true);

        Assert.Multiple(
            () => result.Status.ShouldBe(MutantStatus.Timeout),
            () => result.Duration.TotalSeconds.ShouldBe(seconds, 0.000005));
    }

    [Fact]
    public async Task Workers_that_timed_the_tests_run_the_mutants()
    {
        UseMonitoring();
        await using PythonTestRunner runner = await CoveredAsync(Options(PythonCoverageMode.Monitoring));

        MutantRunResult result = await RunAsync(runner, tests: [TestA], hitLimit: 9);

        Assert.Equal(MutantStatus.Survived, result.Status);
        Assert.Equal(3, runner.ProcessesStarted);
        Assert.Contains("\"hitLimit\":9", _python.Inputs[^1], StringComparison.Ordinal);
        await RunAsync(runner, mutant: 9, tests: [TestA], hitLimit: 9);
        Assert.Equal("9", _python.Calls[^1].Variables["MUTATE_HIT_LIMIT"]);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 1)]
    [InlineData(9, 3)]
    public async Task There_are_no_more_workers_than_tests_and_at_least_one(int concurrency, int workers)
    {
        UseMonitoring();
        _python.Answer(
            new FakeAnswer { WhenArgument = "-c" },
            Worker(new FakeReply { Output = "@@mutate {\"counts\":{},\"times\":{}}\n" }),
            Covers(Lines((TestA, true, 0, []), (TestB, true, 0, []), (TestC, true, 0, []))));

        await using PythonTestRunner runner = await CoveredAsync(Options(PythonCoverageMode.Monitoring, concurrency));

        Assert.Equal(workers, Workers.Length);
        Assert.Equal(1.0, runner.SwitchOverhead);
    }

    [Fact]
    public async Task Without_a_passing_test_there_is_nothing_to_time()
    {
        UseMonitoring();
        _python.Answer(new FakeAnswer { WhenArgument = "-c" }, Covers(Lines((TestA, false, 1, [3]))));

        await using var runner = new PythonTestRunner(Options(PythonCoverageMode.Monitoring));
        CoverageResult coverage = await runner.RunCoveragePassAsync(TestContext.Current.CancellationToken);

        Assert.Equal(1, runner.ProcessesStarted);
        Assert.Null(coverage.StaticHitCounts);
    }

    [Fact]
    public async Task Switches_that_make_nothing_slower_are_no_overhead()
    {
        UseMonitoring();
        _python.Answer(
            new FakeAnswer { WhenArgument = "-c" },
            Worker(Calibration(TestA, "{}", $"{{\"{TestA}\":0.5}}")),
            Covers(Lines((TestA, true, 1, [3]))));

        await using PythonTestRunner runner = await CoveredAsync(Options(PythonCoverageMode.Monitoring));

        Assert.Equal(1.0, runner.SwitchOverhead);
    }

    [Theory]
    [InlineData(5, 120)]
    [InlineData(6, 120)]
    [InlineData(7, 140)]
    public void Timing_the_tests_may_take_twenty_times_as_long_and_two_minutes_anyway(double plainSeconds, double seconds) =>
        Assert.Equal(TimeSpan.FromSeconds(seconds), PythonTestRunner.CalibrationLimit(TimeSpan.FromMinutes(2), plainSeconds));

    [Fact]
    public async Task A_worker_that_hangs_while_it_times_the_tests_is_stopped()
    {
        UseMonitoring();
        _python.Answer(
            new FakeAnswer { WhenArgument = "-c" },
            Worker(new FakeReply { DelayMilliseconds = 60_000 }),
            Covers(Lines((TestA, true, 0.01, [3]))));
        PythonTestRunnerOptions options = Options(PythonCoverageMode.Monitoring);
        await using var runner = new PythonTestRunner(new PythonTestRunnerOptions
        {
            Engine = options.Engine,
            SandboxDirectory = options.SandboxDirectory,
            RuntimeDirectory = options.RuntimeDirectory,
            CoverageFile = options.CoverageFile,
            CoverageMode = options.CoverageMode,
            ProjectRoot = options.ProjectRoot,
            MutantMapFile = options.MutantMapFile,
            CalibrationTimeout = TimeSpan.FromSeconds(1),
        });
        long start = Stopwatch.GetTimestamp();

        CoverageResult coverage = await runner.RunCoveragePassAsync(TestContext.Current.CancellationToken);

        Assert.InRange(Stopwatch.GetElapsedTime(start), TimeSpan.FromSeconds(0.99), TimeSpan.FromSeconds(30));
        Assert.Null(coverage.Tests[0].HitCounts);
        Assert.Equal(1.0, runner.SwitchOverhead);
        Assert.True(await FakeCommand.EndsAsync(Assert.Single(Workers).ProcessId));
        // The time of this test is unknown, so its mutants have no hit limit.
        Python(s_counted, new FakeReply { Output = Survived });
        await RunAsync(runner, hitLimit: 9);
        Assert.Contains("\"hitLimit\":0", _python.Inputs[^1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task Python_without_monitoring_counts_the_switches()
    {
        _python.Answer(new FakeAnswer { WhenArgument = "-c", ExitCode = 3 }, Covers(s_counted));

        await using PythonTestRunner runner = await CoveredAsync(Options(PythonCoverageMode.Monitoring));

        Assert.Equal((PythonCoverageMode.Switch, 1), (runner.CoverageModeUsed, runner.ProcessesStarted));
        Assert.EndsWith(Path.Combine("python", "src"), _python.Calls[^1].Directory, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, "MutantMapFile is required for monitoring coverage.")]
    [InlineData(true, "ProjectRoot is required for monitoring coverage.")]
    public async Task Monitoring_needs_the_project_and_the_mutant_map(bool map, string message)
    {
        UseMonitoring();
        PythonTestRunnerOptions options = Options();
        await using var runner = new PythonTestRunner(new PythonTestRunnerOptions
        {
            Engine = options.Engine,
            SandboxDirectory = options.SandboxDirectory,
            RuntimeDirectory = options.RuntimeDirectory,
            CoverageFile = options.CoverageFile,
            CoverageMode = PythonCoverageMode.Monitoring,
            ProjectRoot = map ? null : options.ProjectRoot,
            MutantMapFile = map ? options.MutantMapFile : null,
        });

        InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(() => runner.RunCoveragePassAsync(TestContext.Current.CancellationToken));

        Assert.Equal(message, error.Message);
    }

    [Fact]
    public async Task The_plain_copy_leaves_out_the_runs_own_output()
    {
        UseMonitoring();
        string sandbox = Path.Combine(_root, "project", "reports", "python", "src");
        Directory.CreateDirectory(sandbox);
        PythonTestRunnerOptions options = Options();

        await using PythonTestRunner runner = await CoveredAsync(new PythonTestRunnerOptions
        {
            Engine = options.Engine,
            SandboxDirectory = sandbox,
            RuntimeDirectory = options.RuntimeDirectory,
            CoverageFile = options.CoverageFile,
            CoverageMode = PythonCoverageMode.Monitoring,
            Concurrency = options.Concurrency,
            ProjectRoot = options.ProjectRoot,
            MutantMapFile = options.MutantMapFile,
        });

        string plain = Path.Combine(_root, "project", "reports", "python", "plain");
        Assert.True(File.Exists(Path.Combine(plain, "tests", "test_a.py")));
        Assert.False(Directory.Exists(Path.Combine(plain, "reports")));
    }

    [Fact]
    public async Task A_worker_runs_one_mutant_after_another()
    {
        Python(
            s_counted,
            new FakeReply { WhenInput = "\"mutant\":3,", Output = $"printed by a test\n@@mutate {{\"killed\":true,\"test\":\"{TestA}\",\"hitLimit\":false}}\n" },
            new FakeReply { WhenInput = "\"mutant\":4,", Output = "@@mutate {\"killed\":false,\"test\":null,\"hitLimit\":true}\n" },
            new FakeReply { Output = Survived });
        await using PythonTestRunner runner = await CoveredAsync();

        MutantRunResult killed = await RunAsync(runner, 3, [TestA, TestC], hitLimit: 40);
        MutantRunResult limited = await RunAsync(runner, 4, hitLimit: 50);
        MutantRunResult survived = await runner.RunMutantAsync(5, [TestB], s_long, freshHost: false, TestContext.Current.CancellationToken);

        Assert.Equal((MutantStatus.Killed, TestA, null), (killed.Status, killed.KillingTestId, killed.Reason));
        Assert.Equal((MutantStatus.HitLimit, null, MutantRunResult.HitLimitReason(50)), (limited.Status, limited.KillingTestId, limited.Reason));
        Assert.Equal((MutantStatus.Survived, null, null), (survived.Status, survived.KillingTestId, survived.Reason));
        Assert.All(new[] { killed, limited, survived }, r => Assert.True(r.Duration > TimeSpan.Zero));
        Assert.Equal(2, runner.ProcessesStarted);
        Assert.Equal(
            [
                $$"""{"mutant":3,"tests":["{{TestA}}","{{TestC}}"],"hitLimit":40}""",
                $$"""{"mutant":4,"tests":["{{TestA}}"],"hitLimit":50}""",
                $$"""{"mutant":5,"tests":["{{TestB}}"],"hitLimit":0}""",
            ],
            _python.Inputs);
        FakeCall worker = Assert.Single(Workers);
        Assert.False(worker.Variables.ContainsKey("MUTATE_COUNT_IMPORT"));
        Assert.False(worker.Variables.ContainsKey("MUTATE_COVERAGE"));
    }

    [Fact]
    public async Task The_time_a_mutant_takes_is_the_workers()
    {
        Python(s_counted, new FakeReply { DelayMilliseconds = 300, Output = Survived });
        await using PythonTestRunner runner = await CoveredAsync();
        long start = Stopwatch.GetTimestamp();

        MutantRunResult result = await RunAsync(runner);

        Assert.InRange(result.Duration, TimeSpan.FromMilliseconds(290), Stopwatch.GetElapsedTime(start));
    }

    [Theory]
    [InlineData(3, "unknown", null)] // a test the pass did not count
    [InlineData(3, TestA, 40)]
    [InlineData(8, TestA, 40)]
    public async Task A_hit_limit_needs_counts(int mutant, string test, int? expected)
    {
        await using PythonTestRunner runner = await CoveredAsync();

        await RunAsync(runner, mutant, [TestC, test], freshHost: true, hitLimit: 40);

        Assert.Equal(expected?.ToString(), _python.Calls[^1].Variables.GetValueOrDefault("MUTATE_HIT_LIMIT"));
    }

    [Theory]
    [InlineData(8, null)] // reached on import, where nothing was counted
    [InlineData(3, "40")]
    public async Task A_mutant_reached_on_import_needs_the_count_of_that(int mutant, string? expected)
    {
        Python(s_counted.Replace("staticCounts", "other", StringComparison.Ordinal));
        await using PythonTestRunner runner = await CoveredAsync();

        await RunAsync(runner, mutant, freshHost: true, hitLimit: 40);

        Assert.Equal(expected, _python.Calls[^1].Variables.GetValueOrDefault("MUTATE_HIT_LIMIT"));
    }

    [Fact]
    public async Task A_worker_that_ends_was_killed_by_the_mutant_and_the_next_one_gets_a_new_worker()
    {
        Python(s_counted, new FakeReply { Times = 1, ExitCode = 1 }, new FakeReply { Output = Survived });
        await using PythonTestRunner runner = await CoveredAsync();

        MutantRunResult died = await RunAsync(runner);
        MutantRunResult next = await RunAsync(runner);

        Assert.Equal((MutantStatus.Killed, null), (died.Status, died.KillingTestId));
        Assert.True(died.Duration > TimeSpan.Zero);
        Assert.Equal((MutantStatus.Survived, 3), (next.Status, runner.ProcessesStarted));
    }

    [Fact]
    public async Task A_worker_that_ended_between_mutants_is_replaced()
    {
        Python(s_counted, new FakeReply { Times = 1, Output = Survived, ExitCode = 0 }, new FakeReply { Output = Survived });
        await using PythonTestRunner runner = await CoveredAsync();
        await RunAsync(runner);
        Assert.True(await FakeCommand.EndsAsync(Assert.Single(Workers).ProcessId));

        MutantRunResult result = await RunAsync(runner);

        Assert.Equal((MutantStatus.Killed, null), (result.Status, result.KillingTestId));
        Assert.Equal(MutantStatus.Survived, (await RunAsync(runner)).Status);
    }

    [Fact]
    public async Task A_worker_past_the_time_limit_is_stopped_with_all_it_started()
    {
        FakeAnswer worker = Worker(new FakeReply { DelayMilliseconds = 60_000 });
        worker.StartsChild = true;
        _python.Answer(worker, Covers(s_counted));
        await using PythonTestRunner runner = await CoveredAsync();

        MutantRunResult result = await RunAsync(runner, timeout: TimeSpan.FromSeconds(1));

        Assert.Equal((MutantStatus.Timeout, null, TimeSpan.FromSeconds(1)), (result.Status, result.KillingTestId, result.Duration));
        FakeCall stopped = Assert.Single(Workers);
        Assert.True(await FakeCommand.EndsAsync(stopped.ProcessId));
        Assert.True(await FakeCommand.EndsAsync(stopped.ChildId!.Value));
        Python(s_counted, new FakeReply { Output = Survived });
        Assert.Equal(MutantStatus.Survived, (await RunAsync(runner)).Status);
        Assert.Equal(3, runner.ProcessesStarted);
    }

    [Fact]
    public async Task A_cancelled_run_is_not_a_timeout()
    {
        Python(s_counted, new FakeReply { DelayMilliseconds = 60_000 });
        await using PythonTestRunner runner = await CoveredAsync();
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(1));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => runner.RunMutantAsync(3, [TestA], s_long, freshHost: false, cancellation.Token));
    }

    [Fact]
    public async Task Disposing_stops_the_workers()
    {
        PythonTestRunner runner = await CoveredAsync();
        await RunAsync(runner);
        int worker = Assert.Single(Workers).ProcessId;

        await runner.DisposeAsync();

        Assert.True(await FakeCommand.EndsAsync(worker));
    }

    [Fact]
    public async Task A_worker_that_does_not_start_shows_what_it_wrote()
    {
        _python.Answer(new FakeAnswer { WhenVariable = "MUTATE_WORKER=1", Output = "one\ntwo\n", ExitCode = 4 }, Covers(s_counted));
        await using PythonTestRunner runner = await CoveredAsync();
        Assert.Equal("A pytest worker did not start: one\ntwo", (await Assert.ThrowsAsync<PythonRunFailedException>(() => RunAsync(runner))).Message);

        _python.Answer(new FakeAnswer { WhenVariable = "MUTATE_WORKER=1", Error = "ImportError\n", ExitCode = 4 });
        Assert.Equal("A pytest worker did not start: ImportError", (await Assert.ThrowsAsync<PythonRunFailedException>(() => RunAsync(runner))).Message);
    }

    [Fact]
    public async Task All_a_worker_wrote_is_read_before_its_end_is_shown()
    {
        // Far more than a pipe holds, so much of it is still to be read when the process ends.
        string[] lines = [.. Enumerable.Range(100_000, 40_000).Select(i => "line " + i)];
        _python.Answer(new FakeAnswer { WhenVariable = "MUTATE_WORKER=1", Error = string.Join('\n', lines) + "\n", ExitCode = 4 });
        await using var runner = new PythonTestRunner(Options());

        PythonRunFailedException error = await Assert.ThrowsAsync<PythonRunFailedException>(() => RunAsync(runner));

        Assert.Equal("A pytest worker did not start: " + string.Join('\n', lines[^200..]), error.Message);
    }

    [Fact]
    public async Task A_worker_that_is_not_ready_in_time_is_stopped()
    {
        _python.Answer(new FakeAnswer { WhenVariable = "MUTATE_WORKER=1", Output = "collecting\n", DelayMilliseconds = 60_000 });
        PythonTestRunnerOptions options = Options();
        await using var runner = new PythonTestRunner(new PythonTestRunnerOptions
        {
            Engine = options.Engine,
            SandboxDirectory = options.SandboxDirectory,
            RuntimeDirectory = options.RuntimeDirectory,
            CoverageFile = options.CoverageFile,
            StartTimeout = TimeSpan.FromSeconds(2),
        });
        long start = Stopwatch.GetTimestamp();

        PythonRunFailedException error = await Assert.ThrowsAsync<PythonRunFailedException>(() => RunAsync(runner));

        Assert.Equal("A pytest worker did not start: collecting", error.Message);
        Assert.InRange(Stopwatch.GetElapsedTime(start), TimeSpan.FromSeconds(1.9), TimeSpan.FromSeconds(30));
        Assert.True(await FakeCommand.EndsAsync(Assert.Single(Workers).ProcessId));
    }

    [Theory]
    [InlineData(3, true)] // asked for
    [InlineData(8, false)] // reached on import
    public async Task A_fresh_process_has_the_mutant_from_the_start(int mutant, bool freshHost)
    {
        await using PythonTestRunner runner = await CoveredAsync();

        MutantRunResult result = await RunAsync(runner, mutant, [TestA, TestC], freshHost: freshHost);

        Assert.Equal((MutantStatus.Survived, null), (result.Status, result.KillingTestId));
        Assert.True(result.Duration > TimeSpan.Zero);
        Assert.Equal(2, runner.ProcessesStarted);
        FakeCall call = _python.Calls[^1];
        Assert.Equal([.. s_pytest, "-x", "-rfE", TestA, TestC], call.Arguments);
        Assert.Equal(mutant.ToString(), call.Variables["MUTATE_ACTIVE"]);
        Assert.False(call.Variables.ContainsKey("MUTATE_HIT_LIMIT"));
        Assert.EndsWith(Path.Combine("python", "src"), call.Directory, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_fresh_process_that_needs_every_test_gets_no_list()
    {
        await using PythonTestRunner runner = await CoveredAsync();

        await RunAsync(runner, tests: [TestA, TestB, TestC], freshHost: true);

        Assert.Equal([.. s_pytest, "-x", "-rfE"], _python.Calls[^1].Arguments);
    }

    [Theory]
    [InlineData(7994, true)] // 16,000 characters with the separators
    [InlineData(7995, false)]
    public async Task A_list_too_long_for_a_command_line_runs_every_test(int length, bool listed)
    {
        string one = new('a', 8000);
        string two = new('b', length);
        await using PythonTestRunner runner = await CoveredAsync();

        await RunAsync(runner, tests: [one, two], freshHost: true);

        Assert.Equal([.. s_pytest, "-x", "-rfE", .. listed ? new[] { one, two } : []], _python.Calls[^1].Arguments);
    }

    [Theory]
    [InlineData(0, "", MutantStatus.Survived, null)]
    [InlineData(5, "no tests ran", MutantStatus.Survived, null)]
    [InlineData(1, "= short test summary =\nFAILED tests/test_a.py::test_one - assert 1\n", MutantStatus.Killed, TestA)]
    [InlineData(2, "not FAILED here\nERROR tests/test_a.py::test_one\n", MutantStatus.Killed, TestA)]
    [InlineData(3, "crashed", MutantStatus.Killed, null)]
    public async Task The_exit_code_of_a_fresh_process_is_the_verdict(int exitCode, string output, MutantStatus status, string? killer)
    {
        await using PythonTestRunner runner = await CoveredAsync();
        _python.Answer(new FakeAnswer { ExitCode = exitCode, Output = output });

        MutantRunResult result = await RunAsync(runner, freshHost: true);

        Assert.Equal((status, killer, null), (result.Status, result.KillingTestId, result.Reason));
        Assert.True(result.Duration > TimeSpan.Zero);
    }

    [Theory]
    [InlineData(86, "mutate.net: hit limit reached", 40, MutantStatus.HitLimit)]
    [InlineData(86, "mutate.net: hit limit reached", 1, MutantStatus.HitLimit)]
    [InlineData(86, "something else", 40, MutantStatus.Killed)]
    [InlineData(1, "mutate.net: hit limit reached", 40, MutantStatus.Killed)]
    [InlineData(86, "mutate.net: hit limit reached", 0, MutantStatus.Killed)]
    public async Task Only_the_switch_itself_reports_a_hit_limit(int exitCode, string error, int hitLimit, MutantStatus expected)
    {
        await using PythonTestRunner runner = await CoveredAsync();
        _python.Answer(new FakeAnswer { ExitCode = exitCode, Error = error });

        MutantRunResult result = await RunAsync(runner, freshHost: true, hitLimit: hitLimit);

        Assert.Equal(expected, result.Status);
        Assert.True(result.Duration > TimeSpan.Zero);
        Assert.Equal(expected == MutantStatus.HitLimit ? MutantRunResult.HitLimitReason(hitLimit) : null, result.Reason);
        Assert.Equal(hitLimit > 0 ? hitLimit.ToString() : null, _python.Calls[^1].Variables.GetValueOrDefault("MUTATE_HIT_LIMIT"));
    }

    [Fact]
    public async Task A_fresh_process_has_a_time_limit()
    {
        await using PythonTestRunner runner = await CoveredAsync();
        _python.Answer(new FakeAnswer { DelayMilliseconds = 60_000 });

        MutantRunResult result = await RunAsync(runner, timeout: TimeSpan.FromSeconds(1), freshHost: true);

        Assert.Equal((MutantStatus.Timeout, null, TimeSpan.FromSeconds(1)), (result.Status, result.KillingTestId, result.Duration));
    }

    [Fact]
    public async Task Without_tests_a_mutant_survives_and_nothing_is_started()
    {
        await using var runner = new PythonTestRunner(Options());

        Assert.Equal(new MutantRunResult(MutantStatus.Survived, null, TimeSpan.Zero), await RunAsync(runner, tests: []));
        Assert.Equal(0, runner.ProcessesStarted);
        await Assert.ThrowsAsync<ArgumentNullException>("testIds", () => runner.RunMutantAsync(1, null!, s_long, freshHost: false, TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData(PythonCoverageMode.Switch)]
    [InlineData(PythonCoverageMode.Monitoring)]
    public async Task Runs_do_not_come_back_to_the_callers_context(PythonCoverageMode mode)
    {
        if (mode == PythonCoverageMode.Monitoring)
        {
            UseMonitoring();
        }

        var context = new CallersContext();
        await using var runner = new PythonTestRunner(Options(mode));

        await context.CheckAsync(() => runner.RunCoveragePassAsync(TestContext.Current.CancellationToken));
        // The first starts a worker, the second uses it, and the third has a process of its own.
        await context.CheckAsync(() => RunAsync(runner));
        await context.CheckAsync(() => RunAsync(runner));
        await context.CheckAsync(() => RunAsync(runner, freshHost: true));
    }
}
