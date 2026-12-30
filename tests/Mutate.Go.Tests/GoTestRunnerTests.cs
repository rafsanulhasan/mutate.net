using MutateNet.Core;
using MutateNet.Testing;

namespace MutateNet.Go.Tests;

/// <summary><see cref="GoTestRunner"/> with fake test binaries.</summary>
public sealed class GoTestRunnerTests : IDisposable
{
    private static readonly TimeSpan s_long = TimeSpan.FromMinutes(1);
    private readonly string _root = Directory.CreateTempSubdirectory("mutate-go-runner-").FullName;
    private readonly FakeCommand _first = new(new FakeAnswer { WhenArgument = "-test.list", Output = "TestA\nTestB\n" }, new FakeAnswer());
    private readonly FakeCommand _second = new(new FakeAnswer { WhenArgument = "-test.list", Output = "TestC\n" }, new FakeAnswer());

    private string Coverage => Path.Combine(_root, "coverage");

    public void Dispose()
    {
        _first.Dispose();
        _second.Dispose();
        TestFolder.Delete(_root);
    }

    private GoTestRunnerOptions Options(int concurrency = 2) => new()
    {
        Engine = new GoEngine("core", "go"),
        Binaries = [new GoTestBinary("example.com/one", _first.FilePath, _root), new GoTestBinary("example.com/two", _second.FilePath, _root)],
        CoverageDirectory = Coverage,
        Concurrency = concurrency,
    };

    private async Task<GoTestRunner> CoveredAsync()
    {
        var runner = new GoTestRunner(Options());
        await runner.RunCoveragePassAsync(TestContext.Current.CancellationToken);
        return runner;
    }

    [Fact]
    public void Options_are_required_and_use_half_the_cores()
    {
        Assert.Throws<ArgumentNullException>("options", () => new GoTestRunner(null!));
        var defaults = new GoTestRunnerOptions { Engine = new GoEngine("core", "go"), Binaries = [], CoverageDirectory = "" };
        Assert.Equal(Platform.HalfTheCores(Environment.ProcessorCount), defaults.Concurrency);
        Assert.Equal(TimeSpan.FromMinutes(5), defaults.CoverageTimeout);
    }

    [Fact]
    public async Task The_coverage_pass_runs_each_test_on_its_own()
    {
        _first.Answer(
            new FakeAnswer { WhenArgument = "-test.list", Output = " TestA \nExampleB\nFuzzC\nBenchmarkD\nMyTest\nMyExample\nMyFuzz\nok\n" },
            new FakeAnswer { WhenArgument = "^TestA$", FileVariable = "MUTATE_COVERAGE", FileText = "3 1\n3 4\n5\n9 9999999999\n" },
            new FakeAnswer { WhenArgument = "^ExampleB$", ExitCode = 1 },
            new FakeAnswer());
        await using var runner = new GoTestRunner(Options());
        File.WriteAllText(Path.Combine(_root, "a_test.go"), "package a\n");

        CoverageResult coverage = await runner.RunCoveragePassAsync(TestContext.Current.CancellationToken);

        Assert.Equal(["0:TestA", "0:ExampleB", "0:FuzzC", "1:TestC"], coverage.Tests.Select(t => t.TestId));
        Assert.Equal(["example.com/one > TestA", "example.com/one > ExampleB", "example.com/one > FuzzC", "example.com/two > TestC"], coverage.Tests.Select(t => t.DisplayName));
        Assert.Equal([true, false, true, true], coverage.Tests.Select(t => t.Passed));
        Assert.Equal([3, 5, 9], coverage.Tests[0].CoveredMutantIds);
        Assert.Equal([4, 1, int.MaxValue], coverage.Tests[0].HitCounts!);
        Assert.All(coverage.Tests.Skip(1), t => Assert.Empty(t.CoveredMutantIds));
        Assert.All(coverage.Tests, t => Assert.Equal(GoTestRunner.Fingerprint(_root), t.Fingerprint));
        Assert.All(coverage.Tests, t => Assert.True(t.Duration > TimeSpan.Zero));
        Assert.Empty(coverage.StaticMutantIds);
        Assert.Equal(6, runner.ProcessesStarted);

        IReadOnlyList<FakeCall> calls = _first.Calls;
        Assert.Equal(["-test.list", "."], calls[0].Arguments);
        FakeCall test = Assert.Single(calls, c => c.Arguments.Contains("^TestA$"));
        Assert.Equal(["-test.run", "^TestA$", "-test.count", "1"], test.Arguments);
        Assert.Equal(Path.Combine(Coverage, "0", "0.txt"), test.Variables["MUTATE_COVERAGE"]);
        Assert.False(test.Variables.ContainsKey("MUTATE_ACTIVE"));
        Assert.False(test.Variables.ContainsKey("MUTATE_HIT_LIMIT"));
        Assert.Equal(Path.GetFileName(_root), Path.GetFileName(test.Directory));
        Assert.Equal(Path.Combine(Coverage, "1", "0.txt"), _second.Calls[^1].Variables["MUTATE_COVERAGE"]);
    }

    [Fact]
    public async Task Coverage_of_an_earlier_run_is_removed()
    {
        string old = Path.Combine(Coverage, "0", "deep");
        Directory.CreateDirectory(old);
        File.WriteAllText(Path.Combine(Coverage, "0", "0.txt"), "7\n");
        await using var runner = new GoTestRunner(Options());

        CoverageResult coverage = await runner.RunCoveragePassAsync(TestContext.Current.CancellationToken);

        Assert.Empty(coverage.Tests[0].CoveredMutantIds);
        Assert.False(Directory.Exists(old));
        Assert.True(Directory.Exists(Path.Combine(Coverage, "0")));
    }

    [Fact]
    public async Task Tests_that_cannot_be_listed_are_an_error()
    {
        _first.Answer(new FakeAnswer { ExitCode = 2, Error = "\nbad ", Output = "flag\n" });
        await using var runner = new GoTestRunner(Options());

        GoRunFailedException error = await Assert.ThrowsAsync<GoRunFailedException>(() => runner.RunCoveragePassAsync(TestContext.Current.CancellationToken));

        Assert.Equal("example.com/one: could not list its tests: bad flag", error.Message);
    }

    [Fact]
    public async Task A_test_that_runs_out_of_time_did_not_pass()
    {
        _first.Answer(new FakeAnswer { WhenArgument = "-test.list", Output = "TestA\n" }, new FakeAnswer { DelayMilliseconds = 60_000 });
        GoTestRunnerOptions options = Options();
        await using var runner = new GoTestRunner(new GoTestRunnerOptions
        {
            Engine = options.Engine,
            Binaries = [options.Binaries[0]],
            CoverageDirectory = Coverage,
            CoverageTimeout = TimeSpan.FromSeconds(2),
        });

        CoverageResult coverage = await runner.RunCoveragePassAsync(TestContext.Current.CancellationToken);

        Assert.False(Assert.Single(coverage.Tests).Passed);
    }

    [Fact]
    public async Task The_coverage_pass_runs_as_many_tests_at_once_as_asked()
    {
        _first.Answer(new FakeAnswer { WhenArgument = "-test.list", Output = "TestA\nTestB\nTestC\n" }, new FakeAnswer { DelayMilliseconds = 200 });
        await using var runner = new GoTestRunner(Options(concurrency: 1));

        await runner.RunCoveragePassAsync(TestContext.Current.CancellationToken);

        FakeCall[] runs = [.. _first.Calls.Skip(1)];
        Assert.Equal(3, runs.Length);
        Assert.All(runs.Zip(runs.Skip(1)), pair => Assert.True(pair.First.Ended <= pair.Second.Started));
    }

    [Fact]
    public async Task A_mutant_runs_only_the_given_tests_and_stops_at_the_first_failure()
    {
        await using GoTestRunner runner = await CoveredAsync();
        _second.Answer(new FakeAnswer { ExitCode = 1, Output = "=== RUN\n    --- FAIL: TestC/case (0.00s)\n--- FAIL: TestC (0.00s)\n" });

        MutantRunResult result = await runner.RunMutantAsync(12, ["1:TestC", "0:TestB", "0:TestA", "5:Unknown"], s_long, freshHost: false, hitLimit: 40, TestContext.Current.CancellationToken);

        Assert.Equal((MutantStatus.Killed, "1:TestC"), (result.Status, result.KillingTestId));
        Assert.True(result.Duration > TimeSpan.Zero);
        FakeCall first = _first.Calls[^1];
        Assert.Equal(["-test.run", "^(TestB|TestA)$", "-test.count", "1", "-test.failfast"], first.Arguments);
        Assert.Equal(("12", "40"), (first.Variables["MUTATE_ACTIVE"], first.Variables["MUTATE_HIT_LIMIT"]));
        Assert.False(first.Variables.ContainsKey("MUTATE_COVERAGE"));
        Assert.True(first.Ended <= _second.Calls[^1].Started);
    }

    [Fact]
    public async Task Packages_run_in_order_and_a_kill_ends_the_run()
    {
        await using GoTestRunner runner = await CoveredAsync();
        _first.Answer(new FakeAnswer { ExitCode = 2, Output = "panic: no test name" });
        int before = runner.ProcessesStarted;

        MutantRunResult result = await runner.RunMutantAsync(1, ["1:TestC", "0:TestA"], s_long, freshHost: true, TestContext.Current.CancellationToken);

        Assert.Equal((MutantStatus.Killed, (string?)null), (result.Status, result.KillingTestId));
        Assert.Equal(before + 1, runner.ProcessesStarted);
        Assert.False(_first.Calls[^1].Variables.ContainsKey("MUTATE_HIT_LIMIT"));
    }

    [Fact]
    public async Task A_mutant_no_test_fails_on_survives()
    {
        await using GoTestRunner runner = await CoveredAsync();

        MutantRunResult result = await runner.RunMutantAsync(1, ["0:TestA", "1:TestC"], s_long, freshHost: false, TestContext.Current.CancellationToken);

        Assert.Equal((MutantStatus.Survived, (string?)null), (result.Status, result.KillingTestId));
        Assert.True(result.Duration > TimeSpan.Zero);
    }

    [Theory]
    [InlineData(86, "mutate.net: hit limit reached", 40, MutantStatus.HitLimit)]
    [InlineData(86, "something else", 40, MutantStatus.Killed)]
    [InlineData(1, "mutate.net: hit limit reached", 40, MutantStatus.Killed)]
    [InlineData(86, "mutate.net: hit limit reached", 0, MutantStatus.Killed)]
    public async Task Only_the_switch_itself_reports_a_hit_limit(int exitCode, string error, int hitLimit, MutantStatus expected)
    {
        await using GoTestRunner runner = await CoveredAsync();
        _first.Answer(new FakeAnswer { ExitCode = exitCode, Error = error });

        MutantRunResult result = await runner.RunMutantAsync(1, ["0:TestA"], s_long, freshHost: false, hitLimit, TestContext.Current.CancellationToken);

        Assert.Equal(expected, result.Status);
        Assert.Equal(expected == MutantStatus.HitLimit ? MutantRunResult.HitLimitReason(40) : null, result.Reason);
    }

    [Fact]
    public async Task The_time_limit_is_for_all_packages_together()
    {
        await using GoTestRunner runner = await CoveredAsync();
        _first.Answer(new FakeAnswer { DelayMilliseconds = 1500 });
        _second.Answer(new FakeAnswer { DelayMilliseconds = 1500 });
        var limit = TimeSpan.FromSeconds(2.5);

        MutantRunResult result = await runner.RunMutantAsync(1, ["0:TestA", "1:TestC"], limit, freshHost: false, TestContext.Current.CancellationToken);

        Assert.Equal(MutantStatus.Timeout, result.Status);
        // Each package on its own would end in time. The timer can be a little late.
        Assert.InRange(result.Duration, limit, TimeSpan.FromSeconds(2.9));
    }

    [Fact]
    public async Task Without_time_left_nothing_is_started()
    {
        await using GoTestRunner runner = await CoveredAsync();
        int before = runner.ProcessesStarted;

        MutantRunResult result = await runner.RunMutantAsync(1, ["0:TestA"], TimeSpan.Zero, freshHost: false, TestContext.Current.CancellationToken);

        Assert.Equal((MutantStatus.Timeout, TimeSpan.Zero), (result.Status, result.Duration));
        Assert.Equal(before, runner.ProcessesStarted);
    }

    [Fact]
    public async Task Tests_are_required()
    {
        await using var runner = new GoTestRunner(Options());

        await Assert.ThrowsAsync<ArgumentNullException>("testIds", () => runner.RunMutantAsync(1, null!, s_long, freshHost: false, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void Reads_the_highest_count_of_each_mutant()
    {
        Dictionary<int, long> counts = GoTestRunner.ReadCoverage(["", "x 5", "0 5", "-1 5", "1 2", "1 8", "1 4", "2", "3 many", "  4   16  "]);

        Assert.Equal(new Dictionary<int, long> { [1] = 8, [2] = 1, [3] = 1, [4] = 16 }, counts);
    }

    [Fact]
    public void A_fingerprint_is_the_names_and_text_of_the_test_files_in_name_order()
    {
        File.WriteAllText(Path.Combine(_root, "b_test.go"), "two\r\nlines");
        File.WriteAllText(Path.Combine(_root, "a_test.go"), "one");
        File.WriteAllText(Path.Combine(_root, "a.go"), "not a test");

        Assert.Equal(ResultCache.HashText("a_test.go\0one\0b_test.go\0two\nlines\0"), GoTestRunner.Fingerprint(_root));
        Assert.Null(GoTestRunner.Fingerprint(Path.Combine(_root, "missing")));
    }

    [Fact]
    public async Task Runs_do_not_come_back_to_the_callers_context()
    {
        await using var runner = new GoTestRunner(Options());
        var context = new CallersContext();

        await context.CheckAsync(() => runner.RunCoveragePassAsync(TestContext.Current.CancellationToken));
        await context.CheckAsync(() => runner.RunMutantAsync(1, ["0:TestA"], s_long, freshHost: false, TestContext.Current.CancellationToken));
    }
}
