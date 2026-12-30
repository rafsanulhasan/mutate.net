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

    private string Coverage(int exit = 0, long memory = 10 << 20) => JsonSerializer.Serialize(new
    {
        exit,
        memory,
        loaded = new[] { "a.php" },
        packages = new[] { "b.php" },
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

    /// <summary>The server gives these replies; the first is for the run that tries out a fork.</summary>
    private static FakeAnswer Serves(params FakeReply[] replies) => new() { WhenArgument = "serve", Output = "@@mutate {\"ready\":true}\n", Replies = [new FakeReply { WhenInput = "\"mutant\":0", Output = Says("survived").Output }, .. replies] };

    /// <summary>The answer of a process of its own: the script writes it next to the request.</summary>
    private FakeAnswer Once(int run, string? json, int delay = 0)
    {
        string request = Path.Combine(Runtime, $"run-{run}.request.json");
        return new FakeAnswer { WhenArgument = request, FileArgument = json is null ? null : request, FileText = json ?? "", DelayMilliseconds = delay, ExitCode = json is null ? 255 : 0 };
    }

    /// <summary>The server for code that runs on load; <paramref name="settled"/> are the mutants it cannot run.</summary>
    private static FakeAnswer Bare(int[] settled, params FakeReply[] replies) =>
        new() { WhenArgument = "bare", Output = $"@@mutate {JsonSerializer.Serialize(new { ready = true, @fixed = settled })}\n", Replies = replies };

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

    private FakeCall[] Servers => [.. _php.Starts.Where(c => c.Arguments.Contains("serve"))];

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
        FakeCall server = Servers.ShouldHaveSingleItem();
        Assert.Multiple(
            () => _php.Starts[1].Arguments.ShouldBe(["-r", "exit(function_exists('pcntl_fork') && function_exists('posix_setsid') ? 0 : 3);"]),
            () => server.Arguments.ShouldBe([script, "serve", Path.Combine(Runtime, "classes.json"), Path.Combine(Runtime, "tests.json")]),
            () => File.ReadAllText(Path.Combine(Runtime, "tests.json")).ShouldBe(JsonSerializer.Serialize(new[] { Adds, Sums, Ends })),
            () => server.Variables.ContainsKey("MUTATE_MAIN").ShouldBeFalse(),
            () => _php.Inputs.ShouldHaveSingleItem().ShouldBe("""{"mutant":0,"tests":[0],"hitLimit":0,"limitOfOthers":0,"memory":0,"timeout":60,"strict":true,"id":1}"""));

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
    public async Task One_server_runs_the_mutants()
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
            () => Servers.ShouldHaveSingleItem(),
            () => Alone.ShouldBeEmpty(),
            // Every test goes without a list, and a test takes along those it needs.
            () => _php.Inputs[1].ShouldBe("""{"mutant":5,"tests":null,"hitLimit":0,"limitOfOthers":0,"memory":0,"timeout":60,"strict":true,"id":2}"""),
            () => _php.Inputs[2].ShouldContain("\"hitLimit\":40,\"limitOfOthers\":214748365900,\"memory\":20971520,", Case.Sensitive),
            () => _php.Inputs[4].ShouldBe("""{"mutant":1,"tests":[0,1],"hitLimit":0,"limitOfOthers":0,"memory":0,"timeout":0.001,"strict":true,"id":5}"""));
    }

    [Theory]
    [InlineData(4, 16)]
    [InlineData(10, 20)]
    [InlineData(50, 100)]
    public async Task A_mutant_may_take_twice_the_memory_of_the_tests(int tests, int most)
    {
        _php.Answer(Covers(Coverage(memory: (long)tests << 20)), CanFork(true), Serves(Says("memory-limit")));
        await using PhpTestRunner runner = await CoveredAsync();

        MutantRunResult result = await RunAsync(runner, hitLimit: 40);

        Assert.Multiple(
            () => _php.Inputs[1].ShouldContain($"\"memory\":{(long)most << 20},", Case.Sensitive),
            () => (result.Status, result.KillingTestId).ShouldBe((MutantStatus.HitLimit, null)),
            () => result.Reason.ShouldBe($"The tests took more than {most} MB of memory; without the mutant they take at most half."));
    }

    [Fact]
    public async Task The_second_look_gives_more_memory_only_to_a_mutant_that_took_too_much()
    {
        Php(Says("memory-limit"), Says("memory-limit"), Says("hit-limit"));
        await using PhpTestRunner runner = await CoveredAsync();

        await RunAsync(runner, mutant: 5, hitLimit: 40);
        MutantRunResult large = await LookAgainAsync(runner, mutant: 5);
        await LookAgainAsync(runner, mutant: 6);

        Assert.Multiple(
            () => _php.Inputs[2].ShouldContain($"\"hitLimit\":4000,\"limitOfOthers\":21474836590000,\"memory\":{25 << 20},", Case.Sensitive),
            () => _php.Inputs[3].ShouldContain($"\"memory\":{20 << 20},", Case.Sensitive),
            () => (large.Status, large.Reason).ShouldBe((MutantStatus.HitLimit, "The tests took more than 25 MB of memory; without the mutant they take at most half.")));
    }

    [Fact]
    public async Task A_loop_that_the_mutant_is_not_part_of_ends_at_a_limit_of_its_own()
    {
        Php(Says("endless-loop"));
        await using PhpTestRunner runner = await CoveredAsync();

        MutantRunResult result = await RunAsync(runner, tests: [Ends], hitLimit: 40);

        Assert.Multiple(
            // Tests that reach few mutants still may do so 100,000 times.
            () => _php.Inputs[1].ShouldContain("\"limitOfOthers\":", Case.Sensitive),
            () => (result.Status, result.Reason).ShouldBe((MutantStatus.HitLimit, MutantRunResult.EndlessLoopReason)));
    }

    [Fact]
    public async Task Tests_without_a_mutant_need_no_process_of_their_own()
    {
        Php(Says("survived"));
        await using PhpTestRunner runner = await CoveredAsync();

        MutantRunResult result = await RunAsync(runner, mutant: 0, freshHost: true);

        Assert.Multiple(
            () => result.Status.ShouldBe(MutantStatus.Survived),
            () => Alone.ShouldBeEmpty());
    }

    private static Task<MutantRunResult> LookAgainAsync(PhpTestRunner runner, int mutant) =>
        runner.LookAgainAsync(mutant, [Adds], s_long, freshHost: false, hitLimit: 4000, TestContext.Current.CancellationToken);

    [Fact]
    public async Task Mutants_run_side_by_side_and_each_gets_its_own_answer()
    {
        // The answers come the other way round, as when the first mutant takes longer.
        Php(
            new FakeReply { WhenInput = "\"mutant\":5", Output = "" },
            new FakeReply { WhenInput = "\"mutant\":6", Output = """
                @@mutate {"id":3,"status":"survived"}
                @@mutate {"id":2,"status":"killed","test":"T"}

                """ });
        await using PhpTestRunner runner = await CoveredAsync();

        Task<MutantRunResult> first = RunAsync(runner);
        while (_php.Inputs.Count < 2)
        {
            await Task.Delay(20, TestContext.Current.CancellationToken);
        }

        MutantRunResult second = await RunAsync(runner, mutant: 6);

        Assert.Multiple(
            () => second.Status.ShouldBe(MutantStatus.Survived),
            () => Servers.ShouldHaveSingleItem());
        ((await first).Status, (await first).KillingTestId).ShouldBe((MutantStatus.Killed, "T"));
    }

    [Fact]
    public async Task A_server_that_ends_is_replaced_and_a_mutant_that_ends_two_was_killed()
    {
        Php(new FakeReply { WhenInput = "\"mutant\":5", ExitCode = 255 }, Says("survived"));
        await using PhpTestRunner runner = await CoveredAsync();

        MutantRunResult killed = await RunAsync(runner);
        MutantRunResult survived = await RunAsync(runner, mutant: 6);

        Assert.Multiple(
            () => (killed.Status, killed.KillingTestId, survived.Status).ShouldBe((MutantStatus.Killed, null, MutantStatus.Survived)),
            () => Servers.Length.ShouldBe(3));
        (await FakeCommand.EndsAsync(Servers[0].ProcessId)).ShouldBeTrue();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_mutant_whose_value_a_server_has_used_goes_elsewhere(bool everywhere)
    {
        FakeAnswer serves = Serves(Says("survived"));
        serves.Output = "@@mutate {\"ready\":true,\"fixed\":[5]}\n";
        _php.Answer(Covers(Coverage()), CanFork(true), serves, Bare(everywhere ? [5] : [], Says("killed", "Bare")), Once(1, """{"status":"killed","test":"Alone"}"""));
        await using PhpTestRunner runner = await CoveredAsync();

        MutantRunResult settled = await RunAsync(runner);
        MutantRunResult other = await RunAsync(runner, mutant: 6);

        Assert.Multiple(
            () => (settled.Status, settled.KillingTestId).ShouldBe((MutantStatus.Killed, everywhere ? "Alone" : "Bare")),
            () => other.Status.ShouldBe(MutantStatus.Survived),
            () => Alone.Select(a => a.Variables["MUTATE_CONSTANT"]).ShouldBe(everywhere ? ["5"] : []));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Code_that_runs_on_load_runs_in_a_fork_that_has_loaded_only_packages(bool freshHost)
    {
        _php.Answer(Covers(Coverage()), CanFork(true), Serves(), Bare([], Says("killed", Adds)));
        await using PhpTestRunner runner = await CoveredAsync();

        MutantRunResult result = await RunAsync(runner, mutant: 8, freshHost: freshHost);

        string[] arguments = _php.Starts.Single(c => c.Arguments.Contains("bare")).Arguments;
        Assert.Multiple(
            () => (result.Status, result.KillingTestId).ShouldBe((MutantStatus.Killed, Adds)),
            () => arguments.ShouldBe([Path.Combine(Runtime, "mutate_phpunit.php"), "bare", Path.Combine(Runtime, "packages.json"), Path.Combine(Runtime, "tests.json")]),
            () => File.ReadAllText(Path.Combine(Runtime, "packages.json")).ShouldBe("[\"b.php\"]"),
            () => Alone.ShouldBeEmpty());
    }

    [Fact]
    public async Task Disposing_stops_the_server()
    {
        PhpTestRunner runner = await CoveredAsync();
        FakeCall server = Servers.ShouldHaveSingleItem();

        await new CallersContext().CheckAsync(async () => await runner.DisposeAsync().ConfigureAwait(false));

        (await FakeCommand.EndsAsync(server.ProcessId)).ShouldBeTrue();
    }

    [Fact]
    public async Task A_cancelled_run_is_not_a_timeout()
    {
        Php(new FakeReply { DelayMilliseconds = 60_000 });
        PhpTestRunner runner = await CoveredAsync();
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(0.3));

        await Should.ThrowAsync<OperationCanceledException>(() => runner.RunMutantAsync(5, [Adds], s_long, freshHost: false, cancellation.Token));
        await runner.DisposeAsync();
        (await FakeCommand.EndsAsync(Servers.ShouldHaveSingleItem().ProcessId)).ShouldBeTrue();
    }

    [Fact]
    public async Task A_server_that_hangs_is_stopped_and_the_mutant_times_out()
    {
        Php(new FakeReply { DelayMilliseconds = 60_000 });
        await using PhpTestRunner runner = await CoveredAsync(Options(grace: TimeSpan.FromSeconds(0.3)));

        MutantRunResult result = await RunAsync(runner, timeout: TimeSpan.FromSeconds(0.2));

        (result.Status, result.Duration).ShouldBe((MutantStatus.Timeout, TimeSpan.FromSeconds(0.2)));
        (await FakeCommand.EndsAsync(Servers.ShouldHaveSingleItem().ProcessId)).ShouldBeTrue();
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
    public async Task A_server_that_does_not_start_shows_what_it_wrote()
    {
        _php.Answer(Covers(Coverage()), CanFork(true), new FakeAnswer { WhenArgument = "serve", Output = "no pcntl\n", ExitCode = 1 });
        (await Should.ThrowAsync<TreeRunFailedException>(() => CoveredAsync())).Message.ShouldBe("The PHPUnit worker did not start: no pcntl");

        _php.Answer(Covers(Coverage()), CanFork(true), new FakeAnswer { WhenArgument = "serve", Output = "slow\n", DelayMilliseconds = 60_000 });
        (await Should.ThrowAsync<TreeRunFailedException>(() => CoveredAsync(Options(startTimeout: TimeSpan.FromSeconds(2))))).Message.ShouldBe("The PHPUnit worker did not start: slow");
        (await FakeCommand.EndsAsync(Servers[^1].ProcessId)).ShouldBeTrue();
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
            () => Servers.ShouldBeEmpty(),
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
        _php.Answer(Covers("""{"exit":1,"memory":0,"loaded":[],"packages":[],"classes":[],"tests":[],"static":[]}"""));
        await using var runner = new PhpTestRunner(Options());

        CoverageResult coverage = await runner.RunCoveragePassAsync(TestContext.Current.CancellationToken);

        Assert.Multiple(
            () => coverage.Tests.ShouldBeEmpty(),
            () => coverage.RunOverhead.ShouldBe(TimeSpan.Zero),
            () => _php.Starts.ShouldHaveSingleItem());
    }

    [Fact]
    public async Task A_fresh_host_is_a_process()
    {
        _php.Answer(Covers(Coverage()), CanFork(true), Serves(), Once(1, null));
        await using PhpTestRunner runner = await CoveredAsync();
        File.WriteAllText(Path.Combine(Runtime, "run-1.answer.json"), "old");

        MutantRunResult result = await RunAsync(runner, freshHost: true);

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
            () => request.ShouldBe(JsonSerializer.Serialize(new { mutant = 5, tests = new[] { Adds }, hitLimit = 0, limitOfOthers = 0, memory = 0, timeout = 3.0, strict = true })),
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
