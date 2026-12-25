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

    private PhpTestRunnerOptions Options(bool noFork = false, string? filter = null, TimeSpan? startTimeout = null, TimeSpan? grace = null) => new()
    {
        Engine = new PhpEngine(new TreeEngine("core"), _php.FilePath),
        SandboxDirectory = _root,
        RuntimeDirectory = Runtime,
        AutoloadFile = "lib/autoload.php",
        NoFork = noFork,
        TestFilter = filter is null ? null : TestFilter.Parse(filter),
        StartTimeout = startTimeout ?? s_long,
        Grace = grace ?? s_long,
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
        Should.Throw<ArgumentNullException>(() => new PhpTestRunner(null!)).ParamName.ShouldBe("options");
        var options = new PhpTestRunnerOptions { Engine = Options().Engine, SandboxDirectory = "", RuntimeDirectory = "" };
        Assert.Multiple(
            () => (options.AutoloadFile, options.NoFork, options.TestFilter, options.StartTimeout).ShouldBe(("vendor/autoload.php", false, null, TimeSpan.FromMinutes(10))),
            () => options.Grace.ShouldBe(TimeSpan.FromSeconds(10)),
            () => new PhpTestRunner(options).Forks.ShouldBeFalse());
    }

    [Fact]
    public async Task The_coverage_pass_reads_what_each_test_reached()
    {
        File.WriteAllText(Path.Combine(Runtime, "coverage.json"), "old");
        await using var runner = new PhpTestRunner(Options());

        CoverageResult coverage = await new CallersContext().CheckAsync(() => runner.RunCoveragePassAsync(TestContext.Current.CancellationToken));

        Assert.Multiple(
            () => coverage.Tests.Select(t => t.TestId).ShouldBe([Adds, Sums, Ends]),
            () => coverage.Tests.Select(t => t.DisplayName).ShouldBe([Adds, Sums, Ends]),
            () => coverage.Tests.Select(t => t.Passed).ShouldBe([true, true, false]),
            () => coverage.Tests.Select(t => t.Duration.TotalMilliseconds).ShouldBe([2, 500, 1]),
            // What the class reached before its tests counts for each of them; a list is a map from 0 on.
            () => Hits(coverage.Tests[0]).ShouldBe([(4, 5), (5, int.MaxValue), (6, 1)]),
            () => Hits(coverage.Tests[1]).ShouldBe([(0, 7), (1, 8), (4, 2), (6, 1)]),
            () => Hits(coverage.Tests[2]).ShouldBeEmpty());
        string hash = ResultCache.HashText("<?php");
        Assert.Multiple(
            () => coverage.Tests.Select(t => t.Fingerprint).ShouldBe([hash, hash, null]),
            () => coverage.Tests.Select(t => t.SourceFile).ShouldBe([TestFile, TestFile, Path.Combine(_root, "gone.php")]),
            () => coverage.StaticMutantIds.ShouldBe([8]),
            () => coverage.StaticHitCounts!.ShouldBe([6]),
            () => Directory.Exists(Path.Combine(Runtime, "hits", "old")).ShouldBeFalse(),
            () => Directory.Exists(Path.Combine(Runtime, "hits")).ShouldBeTrue(),
            () => File.ReadAllText(Path.Combine(Runtime, "classes.json")).ShouldBe("[\"a.php\"]"));

        string script = Path.Combine(Runtime, "mutate_phpunit.php");
        FakeCall call = _php.Starts[0];
        Assert.Multiple(
            () => call.Arguments.ShouldBe([script, "coverage", Path.Combine(Runtime, "coverage.json")]),
            () => (call.Variables["MUTATE_MAIN"], call.Variables["MUTATE_COVERAGE_DIR"], call.Variables["MUTATE_AUTOLOAD"]).ShouldBe(("1", Path.Combine(Runtime, "hits"), "lib/autoload.php")),
            () => call.Variables["PHP_INI_SCAN_DIR"].ShouldEndWith(Path.Combine(Runtime, "ini"), Case.Sensitive),
            // The fastest passing test tried out a fork.
            () => runner.Forks.ShouldBeTrue(),
            () => coverage.RunOverhead.ShouldBeInRange(TimeSpan.FromTicks(1), s_long));
        FakeCall worker = Workers.ShouldHaveSingleItem();
        Assert.Multiple(
            () => _php.Starts[1].Arguments.ShouldBe(["-r", "exit(function_exists('pcntl_fork') && function_exists('posix_setsid') ? 0 : 3);"]),
            () => worker.Arguments.ShouldBe([script, "serve", Path.Combine(Runtime, "classes.json")]),
            () => worker.Variables["TEST_TOKEN"].ShouldBe("1"),
            () => worker.Variables.ContainsKey("MUTATE_MAIN").ShouldBeFalse(),
            () => _php.Inputs.ShouldHaveSingleItem().ShouldBe(JsonSerializer.Serialize(new { mutant = 0, tests = new[] { Adds }, hitLimit = 0, timeout = 60.0, strict = true })));

        static IEnumerable<(int, int)> Hits(TestCoverage test) => test.CoveredMutantIds.Zip(test.HitCounts!);
    }

    [Fact]
    public async Task A_suite_that_does_not_run_or_end_is_an_error()
    {
        // What the last run wrote is not taken for this one's.
        File.WriteAllText(Path.Combine(Runtime, "coverage.json"), Coverage());
        _php.Answer(new FakeAnswer { ExitCode = 255, Output = "Fatal ", Error = "error" });
        (await Should.ThrowAsync<TreeRunFailedException>(() => CoveredAsync())).Message.ShouldBe("PHPUnit could not run the tests (exit code 255): Fatal error");

        _php.Answer(new FakeAnswer { DelayMilliseconds = 60_000 });
        (await Should.ThrowAsync<TreeRunFailedException>(() => CoveredAsync(Options(startTimeout: TimeSpan.FromSeconds(0.3))))).Message.ShouldBe("PHPUnit did not finish within 0 minutes.");
    }

    [Theory]
    [InlineData("Category=slow", new[] { Adds })]
    [InlineData("FullyQualifiedName=Shop.CartTest.testSums", new[] { Sums })]
    [InlineData("ClassName=Shop.TillTest", new[] { Ends })]
    public async Task A_filter_selects_tests(string filter, string[] expected)
    {
        await using var runner = new PhpTestRunner(Options(filter: filter));

        (await runner.RunCoveragePassAsync(TestContext.Current.CancellationToken)).Tests.Select(t => t.TestId).ShouldBe(expected);
    }

    [Fact]
    public async Task A_filter_without_a_match_is_an_error() =>
        (await Should.ThrowAsync<NoTestsSelectedException>(() => CoveredAsync(Options(filter: "Category=none")))).Discovered.ShouldBe(3);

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

        Assert.Multiple(
            () => (killed.Status, killed.KillingTestId).ShouldBe((MutantStatus.Killed, Sums)),
            () => killed.Duration.ShouldBeInRange(TimeSpan.FromTicks(1), s_long),
            () => (limited.Status, limited.Reason).ShouldBe((MutantStatus.HitLimit, MutantRunResult.HitLimitReason(40))),
            () => (late.Status, late.Duration).ShouldBe((MutantStatus.Timeout, TimeSpan.FromSeconds(9))),
            () => (survived.Status, survived.KillingTestId).ShouldBe((MutantStatus.Survived, null)),
            () => Workers.ShouldHaveSingleItem(),
            () => Alone.ShouldBeEmpty(),
            // Every test goes without a list, and a test takes along those it needs.
            () => _php.Inputs[1].ShouldBe("""{"mutant":5,"tests":null,"hitLimit":0,"timeout":60,"strict":true}"""),
            () => _php.Inputs[2].ShouldContain("\"hitLimit\":40", Case.Sensitive),
            () => _php.Inputs[4].ShouldBe(JsonSerializer.Serialize(new { mutant = 1, tests = new[] { Sums, Adds }, hitLimit = 0, timeout = 0.001, strict = true })));
    }

    [Fact]
    public async Task A_worker_that_ends_was_killed_by_the_mutant_and_the_next_one_gets_a_new_worker()
    {
        Php(new FakeReply { WhenInput = "\"mutant\":5", ExitCode = 255 }, Says("survived"));
        await using PhpTestRunner runner = await CoveredAsync();

        MutantRunResult killed = await RunAsync(runner);
        MutantRunResult survived = await RunAsync(runner, mutant: 6);

        Assert.Multiple(
            () => (killed.Status, killed.KillingTestId, survived.Status).ShouldBe((MutantStatus.Killed, null, MutantStatus.Survived)),
            () => Workers.Select(w => w.Variables["TEST_TOKEN"]).ShouldBe(["1", "2"]));
        (await FakeCommand.EndsAsync(Workers[0].ProcessId)).ShouldBeTrue();
    }

    [Fact]
    public async Task Disposing_stops_the_workers()
    {
        PhpTestRunner runner = await CoveredAsync();
        FakeCall worker = Workers.ShouldHaveSingleItem();

        await new CallersContext().CheckAsync(async () => await runner.DisposeAsync().ConfigureAwait(false));

        (await FakeCommand.EndsAsync(worker.ProcessId)).ShouldBeTrue();
    }

    [Fact]
    public async Task A_cancelled_run_is_not_a_timeout()
    {
        Php(new FakeReply { DelayMilliseconds = 60_000 });
        await using PhpTestRunner runner = await CoveredAsync();
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(0.3));

        await Should.ThrowAsync<OperationCanceledException>(() => runner.RunMutantAsync(5, [Adds], s_long, freshHost: false, cancellation.Token));
        (await FakeCommand.EndsAsync(Workers.ShouldHaveSingleItem().ProcessId)).ShouldBeTrue();
    }

    [Fact]
    public async Task A_worker_that_hangs_is_stopped_and_the_mutant_times_out()
    {
        Php(new FakeReply { DelayMilliseconds = 60_000 });
        await using PhpTestRunner runner = await CoveredAsync(Options(grace: TimeSpan.FromSeconds(0.3)));

        MutantRunResult result = await RunAsync(runner, timeout: TimeSpan.FromSeconds(0.2));

        (result.Status, result.Duration).ShouldBe((MutantStatus.Timeout, TimeSpan.FromSeconds(0.2)));
        (await FakeCommand.EndsAsync(Workers.ShouldHaveSingleItem().ProcessId)).ShouldBeTrue();
    }

    [Fact]
    public async Task A_test_that_takes_longer_than_the_whole_run_has_no_overhead()
    {
        _php.Answer(Covers(Coverage().Replace("0.002", "200", StringComparison.Ordinal).Replace("0.5", "100", StringComparison.Ordinal)), CanFork(true), Serves());
        await using var runner = new PhpTestRunner(Options());

        (await runner.RunCoveragePassAsync(TestContext.Current.CancellationToken)).RunOverhead.ShouldBe(TimeSpan.Zero);
    }

    [Fact]
    public async Task A_test_the_coverage_pass_did_not_see_needs_no_other()
    {
        await using PhpTestRunner runner = await CoveredAsync();

        Assert.Multiple(
            () => runner.WithNeeded(["new"]).ShouldBe(["new"]),
            () => runner.WithNeeded([Ends]).ShouldBe([Ends, Sums, Adds]));
    }

    [Fact]
    public async Task A_worker_that_does_not_start_shows_what_it_wrote()
    {
        _php.Answer(Covers(Coverage()), CanFork(true), new FakeAnswer { WhenArgument = "serve", Output = "no pcntl\n", ExitCode = 1 });
        (await Should.ThrowAsync<TreeRunFailedException>(() => CoveredAsync())).Message.ShouldBe("A PHPUnit worker did not start: no pcntl");

        _php.Answer(Covers(Coverage()), CanFork(true), new FakeAnswer { WhenArgument = "serve", Output = "slow\n", DelayMilliseconds = 60_000 });
        (await Should.ThrowAsync<TreeRunFailedException>(() => CoveredAsync(Options(startTimeout: TimeSpan.FromSeconds(2))))).Message.ShouldBe("A PHPUnit worker did not start: slow");
        (await FakeCommand.EndsAsync(Workers[^1].ProcessId)).ShouldBeTrue();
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

        Assert.Multiple(
            () => runner.Forks.ShouldBeFalse(),
            () => coverage.RunOverhead.ShouldBeInRange(TimeSpan.FromTicks(1), s_long),
            () => (result.Status, result.KillingTestId).ShouldBe((MutantStatus.Killed, "T")),
            () => Workers.ShouldBeEmpty(),
            () => _php.Starts.Count(c => c.Arguments[0] == "-r").ShouldBe(noFork ? 0 : 1));
        string run = Path.Combine(Runtime, "run-2");
        Assert.Multiple(
            () => Alone[1].Arguments.ShouldBe([Path.Combine(Runtime, "mutate_phpunit.php"), "once", run + ".request.json", run + ".answer.json"]),
            () => Directory.GetFiles(Runtime, "run-*").ShouldBeEmpty());
    }

    [Fact]
    public async Task A_fork_that_fails_the_passing_test_is_not_used()
    {
        FakeAnswer serves = Serves();
        serves.Replies![0].Output = Says("killed").Output;
        _php.Answer(Covers(Coverage()), CanFork(true), serves, Once(1, """{"status":"survived"}"""));

        await using PhpTestRunner runner = await CoveredAsync();

        Assert.Multiple(
            () => runner.Forks.ShouldBeFalse(),
            () => Alone.ShouldHaveSingleItem());
    }

    [Fact]
    public async Task Without_a_passing_test_nothing_is_tried()
    {
        _php.Answer(Covers("""{"exit":1,"loaded":[],"classes":[],"tests":[],"static":[]}"""));
        await using var runner = new PhpTestRunner(Options());

        CoverageResult coverage = await runner.RunCoveragePassAsync(TestContext.Current.CancellationToken);

        Assert.Multiple(
            () => coverage.Tests.ShouldBeEmpty(),
            () => coverage.RunOverhead.ShouldBe(TimeSpan.Zero),
            () => _php.Starts.ShouldHaveSingleItem());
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
        Assert.Multiple(
            () => (result.Status, result.KillingTestId).ShouldBe((MutantStatus.Killed, null)),
            () => Alone.ShouldHaveSingleItem());
    }

    [Fact]
    public async Task A_process_has_a_time_limit()
    {
        _php.Answer(Covers(Coverage()), CanFork(true), Serves(), Once(1, null, delay: 60_000));
        await using PhpTestRunner runner = await CoveredAsync();

        Task<MutantRunResult> running = RunAsync(runner, timeout: TimeSpan.FromSeconds(3), freshHost: true);
        while (Alone.Length == 0 && !running.IsCompleted)
        {
            await Task.Delay(20, TestContext.Current.CancellationToken);
        }

        string request = await File.ReadAllTextAsync(Path.Combine(Runtime, "run-1.request.json"), TestContext.Current.CancellationToken);
        MutantRunResult result = await running;

        Assert.Multiple(
            () => request.ShouldBe(JsonSerializer.Serialize(new { mutant = 5, tests = new[] { Adds }, hitLimit = 0, timeout = 3.0, strict = true })),
            () => (result.Status, result.Duration).ShouldBe((MutantStatus.Timeout, TimeSpan.FromSeconds(3))));
    }

    [Fact]
    public async Task Tests_are_needed_and_without_one_a_mutant_survives()
    {
        await using var runner = new PhpTestRunner(Options());

        (await Should.ThrowAsync<ArgumentNullException>(() => runner.RunMutantAsync(1, null!, s_long, freshHost: false, TestContext.Current.CancellationToken))).ParamName.ShouldBe("testIds");
        MutantRunResult result = await runner.RunMutantAsync(1, [], s_long, freshHost: false, TestContext.Current.CancellationToken);

        Assert.Multiple(
            () => (result.Status, result.KillingTestId, result.Duration).ShouldBe((MutantStatus.Survived, null, TimeSpan.Zero)),
            () => _php.Starts.ShouldBeEmpty());
    }
}
