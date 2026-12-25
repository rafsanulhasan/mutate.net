using System.Text.Json;
using MutateNet.Core;
using MutateNet.Testing;
using MutateNet.Tree;

namespace MutateNet.Php.Tests;

/// <summary><see cref="PhpTestRunner"/> with a fake PHP that answers as mutate.net's PHPUnit script does.</summary>
public sealed class PhpTestRunnerTests : IDisposable
{
    private const string Adds = @"Shop\CartTest::testAdds";
    private const string Sums = @"Shop\CartTest::testSums";
    private const string Ends = @"Shop\TillTest::testEnds";
    private static readonly TimeSpan s_long = TimeSpan.FromMinutes(1);
    private readonly string _root = Directory.CreateTempSubdirectory("mutate-php-runner-").FullName;
    private readonly FakeCommand _php = new();

    private string Runtime => Path.Combine(_root, "runtime");

    private string TestFile => Path.Combine(_root, "CartTest.php");

    public PhpTestRunnerTests()
    {
        Directory.CreateDirectory(Path.Combine(Runtime, "hits", "old"));
        File.WriteAllText(TestFile, "<?php");
        Php();
    }

    public void Dispose()
    {
        _php.Dispose();
        Directory.Delete(_root, recursive: true);
    }

    private static object Test(string file, string type, double duration, object hits, bool passed = true, string[]? needs = null, string[]? groups = null) =>
        new { file, @class = type, duration, hits, passed, needs = needs ?? [], groups = groups ?? [] };

    private string Coverage(int exit = 0) => JsonSerializer.Serialize(new
    {
        exit,
        loaded = new[] { "a.php" },
        classes = new Dictionary<string, object> { [@"Shop\CartTest"] = new Dictionary<string, long> { ["4"] = 2, ["6"] = 1 } },
        tests = new Dictionary<string, object>
        {
            [Adds] = Test(TestFile, @"Shop\CartTest", 0.002, new Dictionary<string, long> { ["4"] = 3, ["5"] = 9_999_999_999 }, groups: ["slow"]),
            [Sums] = Test(TestFile, @"Shop\CartTest", 0.5, new[] { 7, 8 }, needs: [Adds, "gone"]),
            [Ends] = Test(Path.Combine(_root, "gone.php"), @"Shop\TillTest", 0.001, Array.Empty<int>(), passed: false, needs: [Sums]),
        },
        @static = new Dictionary<string, int> { ["8"] = 6 },
    });

    private static FakeAnswer Covers(string json) => new() { WhenArgument = "coverage", FileArgument = "coverage", FileText = json };

    private static FakeAnswer CanFork(bool can) => new() { WhenArgument = "-r", ExitCode = can ? 0 : 3 };

    private static FakeReply Says(string status, string? test = null) => new() { Output = "noise\n@@mutate " + JsonSerializer.Serialize(new { status, test }) + "\n" };

    /// <summary>Workers give these replies; the first is for the run that tries out a fork.</summary>
    private static FakeAnswer Serves(params FakeReply[] replies) => new() { WhenArgument = "serve", Output = "@@mutate {}\n", Replies = [new FakeReply { WhenInput = "\"mutant\":0", Output = Says("survived").Output }, .. replies] };

    /// <summary>The answer of a process of its own: the script writes it next to the request.</summary>
    private FakeAnswer Once(int run, string? json, int delay = 0)
    {
        string request = Path.Combine(Runtime, $"run-{run}.request.json");
        return new FakeAnswer { WhenArgument = request, FileArgument = json is null ? null : request, FileText = json ?? "", DelayMilliseconds = delay, ExitCode = json is null ? 255 : 0 };
    }

    private void Php(params FakeReply[] replies) => _php.Answer(Covers(Coverage()), CanFork(true), Serves(replies));

    private PhpTestRunnerOptions Options(bool noFork = false, string? filter = null, TimeSpan? startTimeout = null) => new()
    {
        Engine = new PhpEngine(new TreeEngine("core"), _php.FilePath),
        SandboxDirectory = _root,
        RuntimeDirectory = Runtime,
        AutoloadFile = "lib/autoload.php",
        NoFork = noFork,
        TestFilter = filter is null ? null : TestFilter.Parse(filter),
        StartTimeout = startTimeout ?? s_long,
    };

    private async Task<PhpTestRunner> CoveredAsync(PhpTestRunnerOptions? options = null)
    {
        var runner = new PhpTestRunner(options ?? Options());
        await runner.RunCoveragePassAsync(TestContext.Current.CancellationToken);
        return runner;
    }

    private static Task<MutantRunResult> RunAsync(PhpTestRunner runner, int mutant = 5, string[]? tests = null, TimeSpan? timeout = null, bool freshHost = false, int hitLimit = 0) =>
        runner.RunMutantAsync(mutant, tests ?? [Adds], timeout ?? s_long, freshHost, hitLimit, TestContext.Current.CancellationToken);

    private FakeCall[] Workers => [.. _php.Starts.Where(c => c.Arguments.Contains("serve"))];

    private FakeCall[] Alone => [.. _php.Starts.Where(c => c.Arguments.Contains("once"))];

    [Fact]
    public void Options_are_required_and_have_defaults()
    {
        Assert.Throws<ArgumentNullException>("options", () => new PhpTestRunner(null!));
        var options = new PhpTestRunnerOptions { Engine = Options().Engine, SandboxDirectory = "", RuntimeDirectory = "" };
        Assert.Equal(("vendor/autoload.php", false, null, TimeSpan.FromMinutes(10)), (options.AutoloadFile, options.NoFork, options.TestFilter, options.StartTimeout));
        Assert.False(new PhpTestRunner(options).Forks);
    }

    [Fact]
    public async Task The_coverage_pass_reads_what_each_test_reached()
    {
        File.WriteAllText(Path.Combine(Runtime, "coverage.json"), "old");
        await using var runner = new PhpTestRunner(Options());

        CoverageResult coverage = await new CallersContext().CheckAsync(() => runner.RunCoveragePassAsync(TestContext.Current.CancellationToken));

        Assert.Equal([Adds, Sums, Ends], coverage.Tests.Select(t => t.TestId));
        Assert.Equal([Adds, Sums, Ends], coverage.Tests.Select(t => t.DisplayName));
        Assert.Equal([true, true, false], coverage.Tests.Select(t => t.Passed));
        Assert.Equal([2, 500, 1], coverage.Tests.Select(t => t.Duration.TotalMilliseconds));
        // What the class reached before its tests counts for each of them; a list is a map from 0 on.
        Assert.Equal([(4, 5), (5, int.MaxValue), (6, 1)], Hits(coverage.Tests[0]));
        Assert.Equal([(0, 7), (1, 8), (4, 2), (6, 1)], Hits(coverage.Tests[1]));
        Assert.Empty(Hits(coverage.Tests[2]));
        string hash = ResultCache.HashText("<?php");
        Assert.Equal([hash, hash, null], coverage.Tests.Select(t => t.Fingerprint));
        Assert.Equal([TestFile, TestFile, Path.Combine(_root, "gone.php")], coverage.Tests.Select(t => t.SourceFile));
        Assert.Equal([8], coverage.StaticMutantIds);
        Assert.Equal([6], coverage.StaticHitCounts!);
        Assert.False(Directory.Exists(Path.Combine(Runtime, "hits", "old")));
        Assert.True(Directory.Exists(Path.Combine(Runtime, "hits")));
        Assert.Equal("[\"a.php\"]", File.ReadAllText(Path.Combine(Runtime, "classes.json")));

        string script = Path.Combine(Runtime, "mutate_phpunit.php");
        FakeCall call = _php.Starts[0];
        Assert.Equal([script, "coverage", Path.Combine(Runtime, "coverage.json")], call.Arguments);
        Assert.Equal(("1", Path.Combine(Runtime, "hits"), "lib/autoload.php"), (call.Variables["MUTATE_MAIN"], call.Variables["MUTATE_COVERAGE_DIR"], call.Variables["MUTATE_AUTOLOAD"]));
        Assert.EndsWith(Path.Combine(Runtime, "ini"), call.Variables["PHP_INI_SCAN_DIR"], StringComparison.Ordinal);

        // The fastest passing test tried out a fork.
        Assert.True(runner.Forks);
        Assert.InRange(coverage.RunOverhead, TimeSpan.FromTicks(1), s_long);
        FakeCall worker = Assert.Single(Workers);
        Assert.Equal([script, "serve", Path.Combine(Runtime, "classes.json")], worker.Arguments);
        Assert.Equal("1", worker.Variables["TEST_TOKEN"]);
        Assert.False(worker.Variables.ContainsKey("MUTATE_MAIN"));
        Assert.Equal(JsonSerializer.Serialize(new { mutant = 0, tests = new[] { Adds }, hitLimit = 0, timeout = 60.0, strict = true }), Assert.Single(_php.Inputs));

        static IEnumerable<(int, int)> Hits(TestCoverage test) => test.CoveredMutantIds.Zip(test.HitCounts!);
    }

    [Fact]
    public async Task A_suite_that_does_not_run_or_end_is_an_error()
    {
        _php.Answer(new FakeAnswer { ExitCode = 255, Output = "Fatal ", Error = "error" });
        Assert.Equal(
            "PHPUnit could not run the tests (exit code 255): Fatal error",
            (await Assert.ThrowsAsync<TreeRunFailedException>(() => CoveredAsync())).Message);

        _php.Answer(new FakeAnswer { DelayMilliseconds = 60_000 });
        Assert.Equal(
            "PHPUnit did not finish within 0 minutes.",
            (await Assert.ThrowsAsync<TreeRunFailedException>(() => CoveredAsync(Options(startTimeout: TimeSpan.FromSeconds(0.3))))).Message);
    }

    [Theory]
    [InlineData("Category=slow", new[] { Adds })]
    [InlineData("FullyQualifiedName=Shop.CartTest.testSums", new[] { Sums })]
    [InlineData("ClassName=Shop.TillTest", new[] { Ends })]
    public async Task A_filter_selects_tests(string filter, string[] expected)
    {
        await using var runner = new PhpTestRunner(Options(filter: filter));

        Assert.Equal(expected, (await runner.RunCoveragePassAsync(TestContext.Current.CancellationToken)).Tests.Select(t => t.TestId));
    }

    [Fact]
    public async Task A_filter_without_a_match_is_an_error() =>
        Assert.Equal(3, (await Assert.ThrowsAsync<NoTestsSelectedException>(() => CoveredAsync(Options(filter: "Category=none")))).Discovered);

    [Fact]
    public async Task A_warm_worker_runs_one_mutant_after_another()
    {
        Php(
            new FakeReply { WhenInput = "\"mutant\":5", Output = Says("killed", Sums).Output },
            new FakeReply { WhenInput = "\"mutant\":6", Output = Says("hit-limit").Output },
            new FakeReply { WhenInput = "\"mutant\":7", Output = Says("timeout").Output },
            Says("survived"));
        await using PhpTestRunner runner = await CoveredAsync();

        MutantRunResult killed = await RunAsync(runner, tests: [Ends]);
        MutantRunResult limited = await RunAsync(runner, mutant: 6, hitLimit: 40);
        MutantRunResult late = await RunAsync(runner, mutant: 7, timeout: TimeSpan.FromSeconds(9));
        MutantRunResult survived = await RunAsync(runner, mutant: 1, tests: [Sums], timeout: TimeSpan.Zero);

        Assert.Equal((MutantStatus.Killed, Sums), (killed.Status, killed.KillingTestId));
        Assert.InRange(killed.Duration, TimeSpan.FromTicks(1), s_long);
        Assert.Equal((MutantStatus.HitLimit, MutantRunResult.HitLimitReason(40)), (limited.Status, limited.Reason));
        Assert.Equal((MutantStatus.Timeout, TimeSpan.FromSeconds(9)), (late.Status, late.Duration));
        Assert.Equal((MutantStatus.Survived, null), (survived.Status, survived.KillingTestId));
        Assert.Single(Workers);
        Assert.Empty(Alone);
        // Every test goes without a list, and a test takes along those it needs.
        Assert.Equal("""{"mutant":5,"tests":null,"hitLimit":0,"timeout":60,"strict":true}""", _php.Inputs[1]);
        Assert.Contains("\"hitLimit\":40", _php.Inputs[2], StringComparison.Ordinal);
        Assert.Equal(JsonSerializer.Serialize(new { mutant = 1, tests = new[] { Sums, Adds }, hitLimit = 0, timeout = 0.001, strict = true }), _php.Inputs[4]);
    }

    [Fact]
    public async Task A_worker_that_ends_was_killed_by_the_mutant_and_the_next_one_gets_a_new_worker()
    {
        Php(new FakeReply { WhenInput = "\"mutant\":5", ExitCode = 255 }, Says("survived"));
        await using PhpTestRunner runner = await CoveredAsync();

        MutantRunResult killed = await RunAsync(runner);
        MutantRunResult survived = await RunAsync(runner, mutant: 6);

        Assert.Equal((MutantStatus.Killed, null, MutantStatus.Survived), (killed.Status, killed.KillingTestId, survived.Status));
        Assert.Equal(["1", "2"], Workers.Select(w => w.Variables["TEST_TOKEN"]));
        Assert.True(await FakeCommand.EndsAsync(Workers[0].ProcessId));
    }

    [Fact]
    public async Task Disposing_stops_the_workers()
    {
        PhpTestRunner runner = await CoveredAsync();
        FakeCall worker = Assert.Single(Workers);

        await new CallersContext().CheckAsync(async () => await runner.DisposeAsync().ConfigureAwait(false));

        Assert.True(await FakeCommand.EndsAsync(worker.ProcessId));
    }

    [Fact]
    public async Task A_cancelled_run_is_not_a_timeout()
    {
        Php(new FakeReply { DelayMilliseconds = 60_000 });
        await using PhpTestRunner runner = await CoveredAsync();
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(0.3));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => runner.RunMutantAsync(5, [Adds], s_long, freshHost: false, cancellation.Token));
        Assert.True(await FakeCommand.EndsAsync(Assert.Single(Workers).ProcessId));
    }

    [Fact]
    public async Task A_worker_that_does_not_start_shows_what_it_wrote()
    {
        _php.Answer(Covers(Coverage()), CanFork(true), new FakeAnswer { WhenArgument = "serve", Output = "no pcntl\n", ExitCode = 1 });
        Assert.Equal("A PHPUnit worker did not start: no pcntl", (await Assert.ThrowsAsync<TreeRunFailedException>(() => CoveredAsync())).Message);

        _php.Answer(Covers(Coverage()), CanFork(true), new FakeAnswer { WhenArgument = "serve", Output = "slow\n", DelayMilliseconds = 60_000 });
        Assert.Equal(
            "A PHPUnit worker did not start: slow",
            (await Assert.ThrowsAsync<TreeRunFailedException>(() => CoveredAsync(Options(startTimeout: TimeSpan.FromSeconds(2))))).Message);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public async Task Where_php_cannot_fork_each_mutant_gets_its_own_process(bool noFork, bool can)
    {
        _php.Answer(Covers(Coverage(exit: 1)), CanFork(can), Serves(), Once(1, """{"status":"survived"}"""), Once(2, """{"status":"killed","test":"T"}"""));
        await using var runner = new PhpTestRunner(Options(noFork));

        CoverageResult coverage = await runner.RunCoveragePassAsync(TestContext.Current.CancellationToken);
        MutantRunResult result = await new CallersContext().CheckAsync(() => RunAsync(runner));

        Assert.False(runner.Forks);
        Assert.InRange(coverage.RunOverhead, TimeSpan.FromTicks(1), s_long);
        Assert.Equal((MutantStatus.Killed, "T"), (result.Status, result.KillingTestId));
        Assert.Empty(Workers);
        Assert.Equal(noFork ? 0 : 1, _php.Starts.Count(c => c.Arguments[0] == "-r"));
        string run = Path.Combine(Runtime, "run-2");
        Assert.Equal([Path.Combine(Runtime, "mutate_phpunit.php"), "once", run + ".request.json", run + ".answer.json"], Alone[1].Arguments);
        Assert.Empty(Directory.GetFiles(Runtime, "run-*"));
    }

    [Fact]
    public async Task A_fork_that_fails_the_passing_test_is_not_used()
    {
        FakeAnswer serves = Serves();
        serves.Replies![0].Output = Says("killed").Output;
        _php.Answer(Covers(Coverage()), CanFork(true), serves, Once(1, """{"status":"survived"}"""));

        await using PhpTestRunner runner = await CoveredAsync();

        Assert.False(runner.Forks);
        Assert.Single(Alone);
    }

    [Fact]
    public async Task Without_a_passing_test_nothing_is_tried()
    {
        _php.Answer(Covers("""{"exit":1,"loaded":[],"classes":[],"tests":[],"static":[]}"""));
        await using var runner = new PhpTestRunner(Options());

        CoverageResult coverage = await runner.RunCoveragePassAsync(TestContext.Current.CancellationToken);

        Assert.Empty(coverage.Tests);
        Assert.Equal(TimeSpan.Zero, coverage.RunOverhead);
        Assert.Single(_php.Starts);
    }

    [Theory]
    [InlineData(8, false)] // reached while files are loaded
    [InlineData(5, true)]
    public async Task Code_that_runs_on_load_and_a_fresh_host_get_a_process(int mutant, bool freshHost)
    {
        _php.Answer(Covers(Coverage()), CanFork(true), Serves(), Once(1, null));
        await using PhpTestRunner runner = await CoveredAsync();
        File.WriteAllText(Path.Combine(Runtime, "run-1.answer.json"), "old");

        MutantRunResult result = await RunAsync(runner, mutant, freshHost: freshHost);

        // It ended without an answer: the mutant ended the process.
        Assert.Equal((MutantStatus.Killed, null), (result.Status, result.KillingTestId));
        Assert.Single(Alone);
    }

    [Fact]
    public async Task A_process_has_a_time_limit()
    {
        _php.Answer(Covers(Coverage()), CanFork(true), Serves(), Once(1, null, delay: 60_000));
        await using PhpTestRunner runner = await CoveredAsync();

        MutantRunResult result = await RunAsync(runner, timeout: TimeSpan.FromSeconds(0.3), freshHost: true);

        Assert.Equal((MutantStatus.Timeout, TimeSpan.FromSeconds(0.3)), (result.Status, result.Duration));
    }

    [Fact]
    public async Task Tests_are_needed_and_without_one_a_mutant_survives()
    {
        await using var runner = new PhpTestRunner(Options());

        await Assert.ThrowsAsync<ArgumentNullException>("testIds", () => runner.RunMutantAsync(1, null!, s_long, freshHost: false, TestContext.Current.CancellationToken));
        MutantRunResult result = await runner.RunMutantAsync(1, [], s_long, freshHost: false, TestContext.Current.CancellationToken);

        Assert.Equal((MutantStatus.Survived, null, TimeSpan.Zero), (result.Status, result.KillingTestId, result.Duration));
        Assert.Empty(_php.Starts);
    }
}
