using System.Diagnostics;
using MutateNet.Core;
using MutateNet.Testing;

namespace MutateNet.Rust.Tests;

/// <summary><see cref="RustTestRunner"/> with fake test binaries.</summary>
public sealed class RustTestRunnerTests : IDisposable
{
    private static readonly TimeSpan s_long = TimeSpan.FromMinutes(1);
    private readonly string _root = Directory.CreateTempSubdirectory("mutate-rust-runner-").FullName;
    private readonly FakeCommand _first = new(new FakeAnswer { WhenArgument = "--list", Output = "a::one: test\na::two: test\n" }, new FakeAnswer());
    private readonly FakeCommand _second = new(new FakeAnswer { WhenArgument = "--list", Output = "three: test\n" }, new FakeAnswer());

    private string Coverage => Path.Combine(_root, "coverage");

    public void Dispose()
    {
        _first.Dispose();
        _second.Dispose();
        TestFolder.Delete(_root);
    }

    private RustTestRunner Create(TimeSpan? coverageTimeout = null, IReadOnlyList<TestBinary>? binaries = null) => new(new RustTestRunnerOptions
    {
        Binaries = binaries ?? [new TestBinary("shop", "lib", _first.FilePath), new TestBinary("sales", "test", _second.FilePath)],
        PackageDirectory = _root,
        CoverageDirectory = Coverage,
        CoverageTimeout = coverageTimeout ?? s_long,
    });

    private async Task<RustTestRunner> CoveredAsync()
    {
        RustTestRunner runner = Create();
        await runner.RunCoveragePassAsync(TestContext.Current.CancellationToken);
        return runner;
    }

    [Fact]
    public void Options_are_required_and_allow_ten_minutes_for_coverage()
    {
        Assert.Throws<ArgumentNullException>("options", () => new RustTestRunner(null!));
        Assert.Equal(TimeSpan.FromMinutes(10), new RustTestRunnerOptions { Binaries = [], PackageDirectory = "", CoverageDirectory = "" }.CoverageTimeout);
    }

    [Fact]
    public async Task The_coverage_pass_lists_and_runs_each_binary_once()
    {
        _first.Answer(
            new FakeAnswer { WhenArgument = "--list", Output = "a::one: test\r\na::two: test\nslow: benchmark\n\n3 tests, 1 benchmark: tests\nskipped: test\nlost: test\n" },
            new FakeAnswer
            {
                ExitCode = 101,
                Output = "running 4 tests\ntest a::one ... ok\r\ntest a::two ... FAILED\ntest skipped ... ignored, slow\n",
            });
        await using RustTestRunner runner = Create();

        CoverageResult coverage = await runner.RunCoveragePassAsync(TestContext.Current.CancellationToken);

        Assert.Equal(["0:a::one", "0:a::two", "0:skipped", "0:lost", "1:three"], coverage.Tests.Select(t => t.TestId));
        Assert.Equal(["lib > a::one", "lib > a::two", "lib > skipped", "lib > lost", "test sales > three"], coverage.Tests.Select(t => t.DisplayName));
        // A test without an outcome passed when the whole binary did.
        Assert.Equal([true, false, true, false, true], coverage.Tests.Select(t => t.Passed));
        Assert.Equal(4, runner.ProcessesStarted);

        Assert.Equal(["--list", "--format", "terse"], _first.Calls[0].Arguments);
        Assert.False(_first.Calls[0].Variables.ContainsKey("MUTATE_COVERAGE"));
        FakeCall run = _first.Calls[1];
        Assert.Empty(run.Arguments);
        Assert.Equal((Path.Combine(Coverage, "0"), _root, "0"), (run.Variables["MUTATE_COVERAGE"], run.Variables["CARGO_MANIFEST_DIR"], run.Variables["RUST_BACKTRACE"]));
        Assert.False(run.Variables.ContainsKey("MUTATE_ACTIVE"));
        Assert.False(run.Variables.ContainsKey("MUTATE_HIT_LIMIT"));
        Assert.Equal(Path.GetFileName(_root), Path.GetFileName(run.Directory));
        Assert.Equal(Path.Combine(Coverage, "1"), _second.Calls[1].Variables["MUTATE_COVERAGE"]);
    }

    [Fact]
    public async Task Hits_belong_to_the_test_whose_thread_made_them_and_others_to_every_test()
    {
        _first.Answer(
            new FakeAnswer { WhenArgument = "--list", Output = "a::one: test\na::two: test\n" },
            new FakeAnswer
            {
                FolderVariable = "MUTATE_COVERAGE",
                FileText = string.Join('\n', "a::one\t1\t3\t1", "a::one\t1\t3\t4", "a::one\t1\t3\t2", "a::one\t2\t3\t5", "a::one\t1\t8\t9999999999", "main\t0\t5\t2", "\t4\t5\t1", "not a line"),
            });
        await using RustTestRunner runner = Create();

        CoverageResult coverage = await runner.RunCoveragePassAsync(TestContext.Current.CancellationToken);

        // The highest count of each thread, added up.
        Assert.Equal([3, 8], coverage.Tests[0].CoveredMutantIds);
        Assert.Equal([9, int.MaxValue], coverage.Tests[0].HitCounts!);
        Assert.Empty(coverage.Tests[1].CoveredMutantIds);
        Assert.Empty(coverage.Tests[1].HitCounts!);
        Assert.Equal([5], coverage.StaticMutantIds);
        Assert.Equal([3], coverage.StaticHitCounts!);
    }

    [Fact]
    public async Task The_time_of_a_binary_is_shared_by_its_tests()
    {
        _first.Answer(new FakeAnswer { WhenArgument = "--list", Output = "a::one: test\na::two: test\n" }, new FakeAnswer { DelayMilliseconds = 500 });
        await using RustTestRunner runner = Create(binaries: [new TestBinary("shop", "lib", _first.FilePath)]);
        long start = Stopwatch.GetTimestamp();

        CoverageResult coverage = await runner.RunCoveragePassAsync(TestContext.Current.CancellationToken);

        TimeSpan total = coverage.Tests[0].Duration + coverage.Tests[1].Duration;
        Assert.InRange(total, TimeSpan.FromMilliseconds(490), Stopwatch.GetElapsedTime(start));
    }

    [Fact]
    public async Task A_binary_without_tests_is_left_out()
    {
        _first.Answer(new FakeAnswer { WhenArgument = "--list", Output = "0 tests, 0 benchmarks\n" });
        await using RustTestRunner runner = Create();

        CoverageResult coverage = await runner.RunCoveragePassAsync(TestContext.Current.CancellationToken);

        Assert.Equal(["1:three"], coverage.Tests.Select(t => t.TestId));
        Assert.Single(_first.Calls);
        Assert.False(Directory.Exists(Path.Combine(Coverage, "0")));
    }

    [Fact]
    public async Task Coverage_of_an_earlier_run_is_removed()
    {
        Directory.CreateDirectory(Path.Combine(Coverage, "0", "deep"));
        File.WriteAllText(Path.Combine(Coverage, "0", "old.txt"), "a::one\t1\t3\t1\n");
        await using RustTestRunner runner = Create();

        CoverageResult coverage = await runner.RunCoveragePassAsync(TestContext.Current.CancellationToken);

        Assert.Empty(coverage.Tests[0].CoveredMutantIds);
        Assert.True(Directory.Exists(Path.Combine(Coverage, "0")));
        Assert.False(Directory.Exists(Path.Combine(Coverage, "0", "deep")));
    }

    [Fact]
    public async Task Tests_that_cannot_be_listed_are_an_error()
    {
        _second.Answer(new FakeAnswer { ExitCode = 2, Error = "\nmissing library \n" });
        await using RustTestRunner runner = Create();

        RustRunFailedException error = await Assert.ThrowsAsync<RustRunFailedException>(() => runner.RunCoveragePassAsync(TestContext.Current.CancellationToken));

        Assert.Equal("test sales: could not list its tests: missing library", error.Message);
    }

    [Fact]
    public async Task Tests_that_do_not_finish_are_an_error()
    {
        _first.Answer(new FakeAnswer { WhenArgument = "--list", Output = "a::one: test\n" }, new FakeAnswer { DelayMilliseconds = 60_000 });
        var limit = TimeSpan.FromSeconds(3);
        await using RustTestRunner runner = Create(limit);

        RustRunFailedException error = await Assert.ThrowsAsync<RustRunFailedException>(() => runner.RunCoveragePassAsync(TestContext.Current.CancellationToken));

        Assert.Equal($"lib: the tests did not finish within {limit.TotalMinutes} minutes.", error.Message);
    }

    [Fact]
    public async Task A_mutant_runs_only_the_given_tests_in_the_order_of_the_binaries()
    {
        await using RustTestRunner runner = await CoveredAsync();
        _second.Answer(new FakeAnswer { ExitCode = 101, Output = "test other ... ok\ntest three ... FAILED\ntest four ... FAILED\n" });

        MutantRunResult result = await runner.RunMutantAsync(12, ["1:three", "0:a::two", "0:a::one", "5:unknown"], s_long, freshHost: false, hitLimit: 40, TestContext.Current.CancellationToken);

        Assert.Equal((MutantStatus.Killed, "1:three"), (result.Status, result.KillingTestId));
        FakeCall first = _first.Calls[^1];
        Assert.Equal(["--exact", "a::two", "a::one"], first.Arguments);
        Assert.Equal(("12", "40"), (first.Variables["MUTATE_ACTIVE"], first.Variables["MUTATE_HIT_LIMIT"]));
        Assert.False(first.Variables.ContainsKey("MUTATE_COVERAGE"));
        Assert.True(first.Ended <= _second.Calls[^1].Started);
        // Both binaries' time.
        Assert.True(result.Duration >= _second.Calls[^1].Ended - _second.Calls[^1].Started + (first.Ended - first.Started));
    }

    [Fact]
    public async Task A_kill_ends_the_run()
    {
        await using RustTestRunner runner = await CoveredAsync();
        _first.Answer(new FakeAnswer { ExitCode = 134, Error = "aborted before any outcome" });
        int before = runner.ProcessesStarted;

        MutantRunResult result = await runner.RunMutantAsync(1, ["0:a::one", "1:three"], s_long, freshHost: true, TestContext.Current.CancellationToken);

        Assert.Equal((MutantStatus.Killed, (string?)null), (result.Status, result.KillingTestId));
        Assert.True(result.Duration > TimeSpan.Zero);
        Assert.Equal(before + 1, runner.ProcessesStarted);
        Assert.False(_first.Calls[^1].Variables.ContainsKey("MUTATE_HIT_LIMIT"));
    }

    [Fact]
    public async Task A_mutant_no_test_fails_on_survives()
    {
        await using RustTestRunner runner = await CoveredAsync();

        MutantRunResult result = await runner.RunMutantAsync(1, ["0:a::one", "1:three"], s_long, freshHost: false, TestContext.Current.CancellationToken);

        Assert.Equal((MutantStatus.Survived, (string?)null), (result.Status, result.KillingTestId));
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
        await using RustTestRunner runner = await CoveredAsync();
        _first.Answer(new FakeAnswer { ExitCode = exitCode, Error = error });

        MutantRunResult result = await runner.RunMutantAsync(1, ["0:a::one"], s_long, freshHost: false, hitLimit, TestContext.Current.CancellationToken);

        Assert.Equal(expected, result.Status);
        Assert.Equal(expected == MutantStatus.HitLimit ? MutantRunResult.HitLimitReason(hitLimit) : null, result.Reason);
        Assert.Equal(hitLimit > 0, _first.Calls[^1].Variables.ContainsKey("MUTATE_HIT_LIMIT"));
    }

    [Fact]
    public async Task The_time_limit_is_for_all_binaries_together()
    {
        await using RustTestRunner runner = await CoveredAsync();
        _first.Answer(new FakeAnswer { DelayMilliseconds = 1500 });
        _second.Answer(new FakeAnswer { DelayMilliseconds = 1500 });
        var limit = TimeSpan.FromSeconds(2.5);

        MutantRunResult result = await runner.RunMutantAsync(1, ["0:a::one", "1:three"], limit, freshHost: false, TestContext.Current.CancellationToken);

        // Two answers one after the other would take 3 seconds.
        Assert.Equal(MutantStatus.Timeout, result.Status);
        Assert.InRange(result.Duration, limit, TimeSpan.FromSeconds(2.95));
    }

    [Fact]
    public async Task Without_time_left_nothing_is_started()
    {
        await using RustTestRunner runner = await CoveredAsync();
        int before = runner.ProcessesStarted;

        MutantRunResult result = await runner.RunMutantAsync(1, ["0:a::one"], TimeSpan.Zero, freshHost: false, TestContext.Current.CancellationToken);

        Assert.Equal((MutantStatus.Timeout, TimeSpan.Zero), (result.Status, result.Duration));
        Assert.Equal(before, runner.ProcessesStarted);
    }

    [Theory]
    [InlineData(7990, true)] // 15,999 characters with the separators
    [InlineData(7991, false)] // 16,000
    public async Task Names_too_long_for_a_command_line_run_the_whole_binary(int length, bool named)
    {
        string one = new('a', 8003);
        string two = new('b', length);
        _first.Answer(new FakeAnswer { WhenArgument = "--list", Output = $"{one}: test\n{two}: test\n" }, new FakeAnswer());
        await using RustTestRunner runner = await CoveredAsync();

        await runner.RunMutantAsync(1, ["0:" + one, "0:" + two], s_long, freshHost: false, TestContext.Current.CancellationToken);

        Assert.Equal(named ? ["--exact", one, two] : [], _first.Calls[^1].Arguments);
    }

    [Fact]
    public async Task Tests_are_required()
    {
        await using RustTestRunner runner = Create();

        await Assert.ThrowsAsync<ArgumentNullException>("testIds", () => runner.RunMutantAsync(1, null!, s_long, freshHost: false, TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("")]
    [InlineData("x")]
    [InlineData("\t1")]
    [InlineData("a\t5")]
    [InlineData("\t\t5")]
    [InlineData("a\t1\t5")]
    [InlineData("a\t1\tx\t5")]
    [InlineData("a\t1\t5\tx")]
    public void A_line_that_is_not_coverage_is_skipped(string line) => Assert.Null(RustTestRunner.ParseCoverageLine(line));

    [Fact]
    public void A_thread_name_can_hold_a_tab() =>
        Assert.Equal(("a\tb", "12", 34, 56L), RustTestRunner.ParseCoverageLine("a\tb\t12\t34\t56"));

    [Fact]
    public async Task Runs_do_not_come_back_to_the_callers_context()
    {
        await using RustTestRunner runner = Create();
        var context = new CallersContext();

        await context.CheckAsync(() => runner.RunCoveragePassAsync(TestContext.Current.CancellationToken));
        await context.CheckAsync(() => runner.RunMutantAsync(1, ["0:a::one"], s_long, freshHost: false, TestContext.Current.CancellationToken));
    }
}
