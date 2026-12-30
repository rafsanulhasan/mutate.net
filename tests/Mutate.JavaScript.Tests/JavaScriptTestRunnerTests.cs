using System.Diagnostics;
using System.Text.Json;
using MutateNet.Core;
using MutateNet.Testing;

namespace MutateNet.JavaScript.Tests;

/// <summary><see cref="JavaScriptTestRunner"/> with a fake Node.js that answers as mutate-js test does.</summary>
public sealed class JavaScriptTestRunnerTests : IDisposable
{
    private const string Survived = "@@mutate {\"id\":$id,\"killedBy\":null,\"ran\":1,\"hitLimit\":false}\n";
    private static readonly TimeSpan s_long = TimeSpan.FromMinutes(1);
    private readonly string _root = Directory.CreateTempSubdirectory("mutate-js-runner-").FullName;
    private readonly FakeCommand _node = new();

    private string TestFile => Path.Combine(_root, "test", "a.test.ts");

    public JavaScriptTestRunnerTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, "test"));
        File.WriteAllText(TestFile, "one\r\ntwo\n");
        Serve(Run(Survived));
    }

    public void Dispose()
    {
        _node.Dispose();
        Directory.Delete(_root, recursive: true);
    }

    private static FakeReply Run(string output, int times = 0, int delay = 0, int? exitCode = null) =>
        new() { WhenInput = "\"cmd\":\"run\"", Output = output, Times = times, DelayMilliseconds = delay, ExitCode = exitCode };

    private static FakeReply Exit => new() { WhenInput = "\"cmd\":\"exit\"", ExitCode = 0 };

    private static FakeReply Limits => new() { WhenInput = "\"cmd\":\"limits\"", Output = "@@mutate {\"id\":$id}\n" };

    private FakeReply Coverage => new() { WhenInput = "\"cmd\":\"coverage\"", Output = CoverageAnswer(TestJson("a", TestFile)) };

    private static object TestJson(string id, string? file, string? state = "passed", double duration = 1) =>
        new { id, name = "adds " + id, file, state, duration, hits = new[] { 1, 2 }, hitCounts = new[] { 5, 6 } };

    private static string CoverageAnswer(params object[] tests) =>
        "@@mutate {\"id\":$id,\"staticHits\":[3],\"staticHitCounts\":[7],\"errors\":[],\"tests\":" + JsonSerializer.Serialize(tests) + "}\n";

    private static FakeAnswer Server(params FakeReply[] replies) =>
        new() { Output = "starting\n@@mutate {\"id\":0,\"ready\":true,\"runner\":\"tap\",\"mutants\":4,\"errors\":[]}\n", Replies = replies };

    private void Serve(params FakeReply[] replies) => _node.Answer(Server([.. replies, Exit, Coverage, Limits]));

    private JavaScriptTestRunnerOptions Options(int concurrency = 1, int? expected = 4, TimeSpan? startTimeout = null, Func<string, string?>? problem = null, int? most = null) => new()
    {
        Engine = new NodeEngine(_node.FilePath, "cli.mjs"),
        ProjectDirectory = _root,
        Filter = new MutationFilter { ExcludeFiles = ["x.ts"] },
        ExpectedMutants = expected,
        Runner = "tap",
        Concurrency = concurrency,
        MaxConcurrency = most,
        StartTimeout = startTimeout ?? s_long,
        RunnerProblem = problem,
    };

    private static Task<MutantRunResult> RunAsync(JavaScriptTestRunner runner, int mutant = 1, TimeSpan? timeout = null, bool freshHost = false, int hitLimit = 0, params string[] tests) =>
        runner.RunMutantAsync(mutant, tests is [] ? ["a"] : tests, timeout ?? s_long, freshHost, hitLimit, TestContext.Current.CancellationToken);

    private static Task<CoverageResult> CoverAsync(JavaScriptTestRunner runner) => runner.RunCoveragePassAsync(TestContext.Current.CancellationToken);

    [Fact]
    public void Options_are_required_and_have_defaults()
    {
        Assert.Throws<ArgumentNullException>("options", () => new JavaScriptTestRunner(null!));
        var defaults = new JavaScriptTestRunnerOptions { Engine = new NodeEngine("node", "cli.mjs"), ProjectDirectory = "" };
        Assert.Equal((Platform.HalfTheCores(Environment.ProcessorCount), TimeSpan.FromMinutes(2)), (defaults.Concurrency, defaults.StartTimeout));
        Assert.Empty(defaults.RunnerArguments());
        Assert.Equal(["vitest", "jest", "mocha", "jasmine", "karma", "cucumber", "tap", "command"], JavaScriptTestRunnerOptions.Runners);
    }

    [Fact]
    public void Options_become_engine_arguments()
    {
        var options = new JavaScriptTestRunnerOptions
        {
            Engine = new NodeEngine("node", "cli.mjs"),
            ProjectDirectory = "",
            Runner = "mocha",
            RunnerConfig = ".mocharc.json",
            Command = "npm test",
            TestFiles = ["a", "b"],
            NodeArguments = ["--import", "tsx"],
        };

        Assert.Equal(
            ["--runner", "mocha", "--runner-config", ".mocharc.json", "--command", "npm test", "--test-file", "a", "--test-file", "b", "--node-arg", "--import", "--node-arg", "tsx"],
            options.RunnerArguments());
    }

    [Fact]
    public async Task The_coverage_pass_reads_each_test()
    {
        string gone = Path.Combine(_root, "test", "gone.test.ts");
        var sent = new { id = "sent", name = "sent", file = TestFile, state = "failed", duration = 2.5, hits = Array.Empty<int>(), fingerprint = "f1" };
        var bare = new { id = "bare", name = "npm test", file = (string?)null, state = (string?)null, duration = 0, hits = Array.Empty<int>(), hitCounts = (int[]?)null, fingerprint = "f2" };
        FakeReply coverage = Coverage;
        coverage.Output = "printed\n" + CoverageAnswer(TestJson("a", TestFile), TestJson("b", TestFile, "skipped"), TestJson("c", gone, "pending"), sent, bare);
        _node.Answer(Server(coverage, Exit));
        await using var runner = new JavaScriptTestRunner(Options());
        Assert.Null(runner.Runner);
        Assert.Equal(0, runner.ProcessesStarted);

        CoverageResult result = await CoverAsync(runner);

        Assert.Equal(["a", "b", "c", "sent", "bare"], result.Tests.Select(t => t.TestId));
        Assert.Equal(
            ["test/a.test.ts > adds a", "test/a.test.ts > adds b", "test/gone.test.ts > adds c", "test/a.test.ts > sent", "npm test"],
            result.Tests.Select(t => t.DisplayName));
        Assert.Equal([true, true, true, false, false], result.Tests.Select(t => t.Passed));
        Assert.Equal([1, 1, 1, 2.5, 0], result.Tests.Select(t => t.Duration.TotalMilliseconds));
        string fingerprint = ResultCache.HashText("one\ntwo\n");
        Assert.Equal([fingerprint, fingerprint, null, "f1", "f2"], result.Tests.Select(t => t.Fingerprint));
        Assert.Equal([TestFile, TestFile, gone, TestFile, null], result.Tests.Select(t => t.SourceFile));
        Assert.Equal([1, 2], result.Tests[0].CoveredMutantIds);
        Assert.Equal([5, 6], result.Tests[0].HitCounts!);
        Assert.Null(result.Tests[3].HitCounts);
        Assert.Null(result.Tests[4].HitCounts);
        Assert.Equal([3], result.StaticMutantIds);
        Assert.Equal([7], result.StaticHitCounts!);
        Assert.Equal(("tap", 1), (runner.Runner, runner.ProcessesStarted));
        Assert.Equal(["""{"id":1,"cmd":"coverage"}"""], _node.Inputs);
        Assert.Equal(["cli.mjs", "test", "--root", _root, "--mutate", "!x.ts", "--runner", "tap"], Assert.Single(_node.Starts).Arguments);
    }

    [Fact]
    public async Task An_older_engine_sends_no_errors_and_no_counts()
    {
        FakeReply coverage = Coverage;
        coverage.Output = "@@mutate {\"id\":$id,\"tests\":[],\"staticHits\":[]}\n";
        _node.Answer(Server(coverage, Exit));
        await using var runner = new JavaScriptTestRunner(Options());

        CoverageResult result = await CoverAsync(runner);

        Assert.Empty(result.Tests);
        Assert.Null(result.StaticHitCounts);
    }

    [Fact]
    public async Task Test_files_that_do_not_load_stop_the_run_with_the_first_five_errors()
    {
        FakeReply coverage = Coverage;
        coverage.Output = "@@mutate {\"id\":$id,\"errors\":[\"1\",\"2\",null,\"4\",\"5\",\"6\"]}\n";
        _node.Answer(Server(coverage, Exit));
        await using var runner = new JavaScriptTestRunner(Options());

        TestServerFailedException error = await Assert.ThrowsAsync<TestServerFailedException>(() => CoverAsync(runner));

        Assert.Equal("Test files failed to load with no mutant active: 1; 2; ; 4; 5", error.Message);
        // The process that failed is not used again.
        Assert.True(await FakeCommand.EndsAsync(_node.Starts[0].ProcessId));
        Serve(Run(Survived));
        Assert.Equal(MutantStatus.Survived, (await RunAsync(runner)).Status);
        Assert.Equal(2, runner.ProcessesStarted);
    }

    [Fact]
    public async Task A_warm_process_runs_one_mutant_after_another()
    {
        Serve(
            Run("@@mutate {\"id\":999,\"killedBy\":\"other\"}\n@@mutate {\"id\":$id,\"killedBy\":\"a\",\"ran\":1}\n", times: 1),
            Run("@@mutate {\"id\":$id,\"killedBy\":null,\"ran\":3}\n", times: 1),
            Run("@@mutate {\"id\":$id,\"killedBy\":null,\"ran\":0,\"hitLimit\":false}\n"));
        await using var runner = new JavaScriptTestRunner(Options());
        await CoverAsync(runner);

        MutantRunResult killed = await RunAsync(runner, 7, hitLimit: 40, freshHost: true, tests: ["a", "z"]);
        MutantRunResult survived = await runner.RunMutantAsync(8, [], s_long, TestContext.Current.CancellationToken);
        MutantRunResult nothing = await runner.RunMutantAsync(9, ["z"], s_long, freshHost: true, TestContext.Current.CancellationToken);

        Assert.Equal((MutantStatus.Killed, "a", null), (killed.Status, killed.KillingTestId, killed.Reason));
        Assert.Equal((MutantStatus.Survived, null, null), (survived.Status, survived.KillingTestId, survived.Reason));
        Assert.Equal((MutantStatus.RuntimeError, null, null), (nothing.Status, nothing.KillingTestId, nothing.Reason));
        Assert.All(new[] { killed, survived, nothing }, r => Assert.True(r.Duration > TimeSpan.Zero));
        Assert.Equal(1, runner.ProcessesStarted);
        Assert.Equal(
            [
                """{"id":2,"cmd":"limits","loopLimits":[10000,10000,10000,10000,10000]}""",
                $$"""{"id":3,"cmd":"run","mutant":7,"hitLimit":40,"watch":{"after":253,"patience":0},"fresh":true,"tests":[{"id":"a","file":{{JsonSerializer.Serialize(TestFile)}}},{"id":"z"}]}""",
                """{"id":4,"cmd":"run","mutant":8,"tests":[]}""",
                """{"id":5,"cmd":"run","mutant":9,"fresh":true,"tests":[{"id":"z"}]}""",
            ],
            _node.Inputs.Skip(1));
    }

    [Theory]
    [InlineData("\"hitLimit\":true", 1)]
    [InlineData("\"hitLimit\":true,\"busy\":false", 1)]
    [InlineData("\"hitLimit\":true,\"busy\":true", 2)] // its tests go on, so only stopping it ends them
    public async Task A_mutant_past_its_hit_limit(string answer, int processes)
    {
        Serve(Run($"@@mutate {{\"id\":$id,\"killedBy\":\"a\",{answer}}}\n", times: 1), Run(Survived));
        await using var runner = new JavaScriptTestRunner(Options());

        MutantRunResult result = await RunAsync(runner, hitLimit: 40);

        Assert.Equal((MutantStatus.HitLimit, null, MutantRunResult.HitLimitReason(40)), (result.Status, result.KillingTestId, result.Reason));
        Assert.True(result.Duration > TimeSpan.Zero);
        if (processes == 2)
        {
            // Killed, not asked to exit.
            Assert.True(await FakeCommand.EndsAsync(_node.Starts[0].ProcessId));
            Assert.Empty(_node.Calls);
        }

        Assert.Equal(MutantStatus.Survived, (await RunAsync(runner)).Status);
        Assert.Equal(processes, runner.ProcessesStarted);
    }

    [Fact]
    public async Task A_process_past_the_time_limit_is_killed_with_all_it_started_and_replaced()
    {
        FakeAnswer server = Server(Exit);
        server.StartsChild = true;
        _node.Answer(server);
        await using var runner = new JavaScriptTestRunner(Options());

        MutantRunResult result = await RunAsync(runner, timeout: TimeSpan.FromSeconds(1));

        Assert.Equal((MutantStatus.Timeout, null, TimeSpan.FromSeconds(1)), (result.Status, result.KillingTestId, result.Duration));
        FakeCall killed = Assert.Single(_node.Starts);
        Assert.True(await FakeCommand.EndsAsync(killed.ProcessId));
        Assert.True(await FakeCommand.EndsAsync(killed.ChildId!.Value));
        // It was not asked to exit, which it would have done.
        Assert.Empty(_node.Calls);
        Serve(Run(Survived));
        Assert.Equal(MutantStatus.Survived, (await RunAsync(runner)).Status);
        Assert.Equal(2, runner.ProcessesStarted);
    }

    [Fact]
    public async Task The_coverage_pass_has_the_start_time_limit()
    {
        _node.Answer(Server(Exit));
        await using var runner = new JavaScriptTestRunner(Options(startTimeout: TimeSpan.FromSeconds(2.5)));

        TestServerTimeoutException error = await Assert.ThrowsAsync<TestServerTimeoutException>(() => CoverAsync(runner));

        Assert.Equal("The test runner did not answer within 2500 ms.", error.Message);
    }

    [Fact]
    public async Task A_process_that_crashes_is_a_runtime_error_and_is_replaced()
    {
        Serve(Run("", times: 1, exitCode: 9), Run("@@mutate {\"id\":$id,\"error\":\"boom\"}\n", times: 1), Run(Survived));
        await using var runner = new JavaScriptTestRunner(Options());

        MutantRunResult crashed = await RunAsync(runner);
        MutantRunResult failed = await RunAsync(runner);
        MutantRunResult after = await RunAsync(runner);

        Assert.All(new[] { crashed, failed }, r => Assert.Equal((MutantStatus.RuntimeError, null), (r.Status, r.KillingTestId)));
        Assert.All(new[] { crashed, failed }, r => Assert.True(r.Duration > TimeSpan.Zero));
        Assert.Equal((MutantStatus.Survived, 3), (after.Status, runner.ProcessesStarted));
    }

    [Fact]
    public async Task A_process_that_ended_between_mutants_is_a_runtime_error_and_is_replaced()
    {
        Serve(Run(Survived, times: 1, exitCode: 0), Run(Survived));
        await using var runner = new JavaScriptTestRunner(Options());
        await RunAsync(runner);
        Assert.True(await FakeCommand.EndsAsync(_node.Starts[0].ProcessId));

        Assert.Equal(MutantStatus.RuntimeError, (await RunAsync(runner)).Status);
        Assert.Equal(MutantStatus.Survived, (await RunAsync(runner)).Status);
    }

    [Theory]
    [InlineData("@@mutate {\"id\":0,\"error\":\"no config\"}\n", "", "The test runner did not start: no config")]
    [InlineData("hello\n", "", "The test runner exited with code 5 before answering.")]
    [InlineData("", "\nTypeError: x\n", "The test runner exited with code 5 before answering. \nTypeError: x")]
    public async Task A_process_that_does_not_start_says_why(string output, string errorOutput, string message)
    {
        _node.Answer(new FakeAnswer { Output = output, Error = errorOutput, ExitCode = 5 });
        await using var runner = new JavaScriptTestRunner(Options());

        TestServerFailedException error = await Assert.ThrowsAsync<TestServerFailedException>(() => CoverAsync(runner));

        Assert.Equal(message, error.Message);
        Assert.Equal(0, runner.ProcessesStarted);
        Assert.Null(runner.Runner);
        // For a mutant that is a runtime error, and each one tries again.
        Assert.Equal(new MutantRunResult(MutantStatus.RuntimeError, null, TimeSpan.Zero), await RunAsync(runner));
        Serve(Run(Survived));
        Assert.Equal(MutantStatus.Survived, (await RunAsync(runner)).Status);
    }

    [Fact]
    public async Task A_process_that_goes_on_after_a_failed_start_is_ended()
    {
        _node.Answer(new FakeAnswer { Output = "@@mutate {\"id\":0,\"error\":\"no config\"}\n", Replies = [Exit] });
        await using var runner = new JavaScriptTestRunner(Options());

        await Assert.ThrowsAsync<TestServerFailedException>(() => CoverAsync(runner));

        Assert.Single(_node.Calls);
    }

    [Fact]
    public async Task A_failed_coverage_pass_says_why()
    {
        FakeReply coverage = Coverage;
        coverage.Output = "@@mutate {\"id\":$id,\"error\":\"Error: no tests\"}\n";
        _node.Answer(Server(coverage, Exit));
        await using var runner = new JavaScriptTestRunner(Options());

        Assert.Equal("mutate-js: Error: no tests", (await Assert.ThrowsAsync<TestServerFailedException>(() => CoverAsync(runner))).Message);
    }

    [Theory]
    [InlineData(5, false, "The test runner found 4 mutants, but the analysis found 5. Did the sources change during the run?")]
    [InlineData(5, true, "no tap here")]
    [InlineData(4, true, "no tap here")]
    public async Task A_process_that_does_not_fit_is_stopped(int expected, bool problem, string message)
    {
        await using var runner = new JavaScriptTestRunner(Options(expected: expected, problem: problem ? name => $"no {name} here" : null));

        TestServerFailedException error = await Assert.ThrowsAsync<TestServerFailedException>(() => CoverAsync(runner));

        Assert.Equal(message, error.Message);
        Assert.Equal(0, runner.ProcessesStarted);
        Assert.Equal(["""{"id":-1,"cmd":"exit"}"""], _node.Inputs);
        Assert.True(await FakeCommand.EndsAsync(_node.Starts[0].ProcessId));
    }

    [Fact]
    public async Task Without_an_expected_number_of_mutants_any_is_right()
    {
        await using var runner = new JavaScriptTestRunner(Options(expected: null, problem: _ => null));

        Assert.Equal(MutantStatus.Survived, (await RunAsync(runner)).Status);
    }

    [Theory]
    [InlineData(2, null)]
    [InlineData(2, 1)]
    // More than the usual number, for when cores stay idle.
    [InlineData(1, 2)]
    public async Task Mutants_run_at_once_up_to_the_concurrency(int concurrency, int? most)
    {
        Serve(Run(Survived, delay: 500));
        await using var runner = new JavaScriptTestRunner(Options(concurrency, most: most));
        await RunAsync(runner);
        Assert.Equal(1, runner.ProcessesStarted);

        MutantRunResult[] results = await Task.WhenAll(Enumerable.Range(1, 5).Select(i => RunAsync(runner, i)));

        Assert.All(results, r => Assert.Equal(MutantStatus.Survived, r.Status));
        Assert.Equal(2, runner.ProcessesStarted);
    }

    [Fact]
    public async Task A_mutant_that_waits_for_a_process_gets_a_new_one_when_that_is_killed()
    {
        Serve(new FakeReply { WhenInput = "\"mutant\":1,", DelayMilliseconds = 60_000 }, Run(Survived));
        await using var runner = new JavaScriptTestRunner(Options());

        Task<MutantRunResult> hangs = RunAsync(runner, 1, timeout: TimeSpan.FromSeconds(1));
        Task<MutantRunResult> waits = RunAsync(runner, 2);

        Assert.Equal(MutantStatus.Timeout, (await hangs).Status);
        Assert.Equal(MutantStatus.Survived, (await waits.WaitAsync(s_long, TestContext.Current.CancellationToken)).Status);
    }

    [Fact]
    public async Task A_cancelled_run_is_not_a_timeout()
    {
        Serve(Run(Survived, delay: 60_000));
        await using var runner = new JavaScriptTestRunner(Options());
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(2));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => runner.RunMutantAsync(1, ["a"], s_long, freshHost: false, cancellation.Token));
    }

    [Fact]
    public async Task Disposing_asks_every_process_to_exit_and_removes_what_it_left()
    {
        var runner = new JavaScriptTestRunner(Options());
        await RunAsync(runner);
        int process = Assert.Single(_node.Starts).ProcessId;
        string sandboxes = Path.Combine(_root, ".mutate", "sandbox");
        Directory.CreateDirectory(Path.Combine(sandboxes, process.ToString(), "src"));

        await runner.DisposeAsync();

        Assert.Equal("""{"id":-1,"cmd":"exit"}""", _node.Inputs[^1]);
        Assert.Equal(process, Assert.Single(_node.Calls).ProcessId);
        Assert.True(Directory.Exists(Path.Combine(_root, ".mutate")));
        Assert.False(Directory.Exists(sandboxes));
        await Assert.ThrowsAsync<ObjectDisposedException>(() => RunAsync(runner));
    }

    [Fact]
    public async Task A_disposed_runner_starts_no_process()
    {
        var runner = new JavaScriptTestRunner(Options());

        await runner.DisposeAsync();

        await Assert.ThrowsAsync<ObjectDisposedException>(() => RunAsync(runner));
        Assert.Empty(_node.Starts);
    }

    [Fact]
    public async Task Another_processs_copy_is_left_alone()
    {
        var runner = new JavaScriptTestRunner(Options());
        await RunAsync(runner);
        string own = Path.Combine(_root, ".mutate", "sandbox", Assert.Single(_node.Starts).ProcessId.ToString());
        string other = Path.Combine(_root, ".mutate", "sandbox", "other");
        Directory.CreateDirectory(own);
        Directory.CreateDirectory(other);

        await runner.DisposeAsync();

        Assert.False(Directory.Exists(own));
        Assert.True(Directory.Exists(other));
    }

    [Fact]
    public async Task A_process_that_does_not_exit_is_killed()
    {
        _node.Answer(Server(Run(Survived)));
        var runner = new JavaScriptTestRunner(Options());
        await RunAsync(runner);
        long start = Stopwatch.GetTimestamp();

        await runner.DisposeAsync();

        Assert.InRange(Stopwatch.GetElapsedTime(start), TimeSpan.FromSeconds(4.9), TimeSpan.FromSeconds(30));
        Assert.True(await FakeCommand.EndsAsync(_node.Starts[0].ProcessId));
        Assert.Empty(_node.Calls);
    }

    [Fact]
    public async Task Tests_are_required()
    {
        await using var runner = new JavaScriptTestRunner(Options());

        await Assert.ThrowsAsync<ArgumentNullException>("testIds", () => runner.RunMutantAsync(1, null!, s_long, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Runs_do_not_come_back_to_the_callers_context()
    {
        var context = new CallersContext();
        Serve(Run(Survived, delay: 200));
        var runner = new JavaScriptTestRunner(Options());

        await context.CheckAsync(() => CoverAsync(runner));
        // The second waits for the only process.
        await context.CheckAsync(() => Task.WhenAll(RunAsync(runner), RunAsync(runner)));
        await context.CheckAsync(async () => await runner.DisposeAsync().ConfigureAwait(false));

        // The first run of this one starts its process.
        await using var fresh = new JavaScriptTestRunner(Options());
        await context.CheckAsync(() => RunAsync(fresh));
    }

    [Fact]
    public async Task Disposing_waits_for_every_process()
    {
        FakeAnswer slow = Server(Run(Survived, delay: 500), new FakeReply { WhenInput = "\"cmd\":\"exit\"", DelayMilliseconds = 1000, ExitCode = 0 });
        slow.Times = 1;
        _node.Answer(slow, Server(Run(Survived, delay: 500), Exit));
        var runner = new JavaScriptTestRunner(Options(concurrency: 2));
        await Task.WhenAll(RunAsync(runner), RunAsync(runner));
        _node.Starts.Count.ShouldBe(2);

        await runner.DisposeAsync();

        _node.Calls.Count.ShouldBe(2); // both have ended by themselves
    }

    [Fact]
    public async Task A_process_is_told_the_loop_limits_once_and_each_run_when_to_count()
    {
        await using var runner = new JavaScriptTestRunner(Options());
        await Should.NotThrowAsync(() => CoverAsync(runner));
        await RunAsync(runner, hitLimit: 1000);
        await RunAsync(runner);
        await runner.LookAgainAsync(1, ["a"], s_long, freshHost: false, hitLimit: 100_000, TestContext.Current.CancellationToken);

        string[] requests = [.. _node.Inputs.Where(l => l.Contains("limits", StringComparison.Ordinal) || l.Contains("\"run\"", StringComparison.Ordinal))];
        Assert.Multiple(
            () => requests.Length.ShouldBe(4),
            // Places 1 and 2 are reached 5 and 6 times by the test, 3 only on import; 10,000 is the least.
            () => requests[0].ShouldContain("\"loopLimits\":[10000,10000,10000,10000,10000]"),
            // The test takes 1 ms.
            () => requests[1].ShouldContain("\"watch\":{\"after\":253,\"patience\":0}"),
            () => requests[2].ShouldNotContain("watch"),
            () => requests[3].ShouldContain("\"hitLimit\":100000,\"watch\":{\"after\":0,\"patience\":501.5}"));
    }

    [Theory]
    [InlineData(",\"loopStopped\":true", "loop watch")]
    [InlineData("", "hit limit")]
    public async Task The_verdict_says_whether_the_mutant_or_another_place_ran_too_often(string more, string expected)
    {
        Serve(Run("@@mutate {\"id\":$id,\"killedBy\":\"a\",\"ran\":1,\"hitLimit\":true" + more + "}\n"));
        await using var runner = new JavaScriptTestRunner(Options());

        MutantRunResult result = await RunAsync(runner, hitLimit: 1000);

        result.Status.ShouldBe(MutantStatus.HitLimit);
        result.Reason.ShouldBe(expected == "loop watch" ? MutantRunResult.EndlessLoopReason : MutantRunResult.HitLimitReason(1000));
    }

    [Fact]
    public void Loop_limits_are_a_hundred_times_what_the_tests_and_the_imports_need()
    {
        TestCoverage Test(string id, int[] mutants, int[]? counts) => new(id, id, true, TimeSpan.Zero, mutants, HitCounts: counts);

        JavaScriptTestRunner.LoopLimits(new CoverageResult([Test("a", [1, 2], [150, int.MaxValue]), Test("b", [1, 3], null)], [1], [50]), 3).ShouldBe([10_000, 20_000, int.MaxValue, 10_000]);
    }
}
