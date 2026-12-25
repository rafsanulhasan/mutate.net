using MutateNet.Core;
using MutateNet.Testing;

namespace MutateNet.Compiled.Tests;

/// <summary><see cref="CompiledTestRunner"/> with a fake engine, so every answer it can give is covered.</summary>
public sealed class CompiledTestRunnerTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("mutate-wasm-runner-").FullName;
    private readonly FakeCommand _core = new();

    public void Dispose()
    {
        _core.Dispose();
        Directory.Delete(_root, recursive: true);
    }

    private static FakeReply List(params string[] tests) => new() { WhenInput = "\"list\"", Output = $$"""{"id":$id,"tests":["{{string.Join("\",\"", tests)}}"]}""" + "\n" };

    private static FakeReply Coverage(string test, string outcome = "passed", string output = "") => new()
    {
        WhenInput = $"\"test\":\"{test}\",\"timeoutMs\":600000,\"coverage\":true",
        Output = $$"""{"id":$id,"outcome":"{{outcome}}","ms":2.5,"hits":[[1,3],[2,5000000000]],"output":"{{output}}"}""" + "\n",
    };

    private static FakeReply Run(string test, string outcome, int times = 0) => new()
    {
        WhenInput = $"\"test\":\"{test}\"",
        Times = times,
        Output = $$"""{"id":$id,"outcome":"{{outcome}}","ms":100}""" + "\n",
    };

    private CompiledTestRunner Create(params FakeReply[] replies)
    {
        string module = Path.Combine(_root, "unit-0123456789abcdef.wasm");
        File.WriteAllText(module, "module");
        _core.Answer(new FakeAnswer { Replies = replies });
        return new CompiledTestRunner(new CompiledTestRunnerOptions
        {
            Engine = new CompiledEngine(CompiledKind.Wasm, _core.FilePath),
            Modules = [module],
            MutatedModules = ["/out/0.wasm"],
            ProjectDirectory = _root,
            Concurrency = 3,
        });
    }

    private static async Task<MutantRunResult> RunAsync(CompiledTestRunner runner, params string[] tests)
    {
        await runner.RunCoveragePassAsync(TestContext.Current.CancellationToken);
        return await runner.RunMutantAsync(7, tests, TimeSpan.FromSeconds(5), freshHost: false, hitLimit: 1000, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Coverage_has_every_test_with_what_it_reached()
    {
        await using CompiledTestRunner runner = Create(List("a", "b"), Coverage("a"), Coverage("b"));

        CoverageResult coverage = await runner.RunCoveragePassAsync(TestContext.Current.CancellationToken);

        Assert.Equal(["0:a", "0:b"], coverage.Tests.Select(t => t.TestId));
        TestCoverage test = coverage.Tests[0];
        Assert.Equal(("unit > a", true, TimeSpan.FromMilliseconds(2.5)), (test.DisplayName, test.Passed, test.Duration));
        Assert.Equal([1, 2], test.CoveredMutantIds);
        Assert.Equal([3, int.MaxValue], test.HitCounts!);
        // The hash of the module's bytes: a kept verdict counts only for the same module.
        Assert.Equal(Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData("module"u8)), test.Fingerprint);
        Assert.Empty(coverage.StaticMutantIds);
    }

    [Fact]
    public async Task Tests_that_fail_without_a_mutant_are_named_with_the_first_ones_output()
    {
        await using CompiledTestRunner runner = Create(List("a", "b", "c"), Coverage("a"), Coverage("b", "failed", "assertion failed\\n"), Coverage("c", "timeout"));

        CompiledRunFailedException error = await Assert.ThrowsAsync<CompiledRunFailedException>(() => runner.RunCoveragePassAsync(TestContext.Current.CancellationToken));

        Assert.Equal("2 of 3 tests fail without a mutant:\n  unit > b\n  unit > c\nOutput of unit > b:\nassertion failed", error.Message.ReplaceLineEndings("\n"));
    }

    [Fact]
    public async Task A_test_that_does_not_end_without_a_mutant_says_so()
    {
        await using CompiledTestRunner runner = Create(List("a"), Coverage("a", "timeout"));

        CompiledRunFailedException error = await Assert.ThrowsAsync<CompiledRunFailedException>(() => runner.RunCoveragePassAsync(TestContext.Current.CancellationToken));

        Assert.EndsWith("It did not finish within 10 minutes.", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("passed", "passed", MutantStatus.Survived, null, 200)]
    [InlineData("failed", "passed", MutantStatus.Killed, "0:a", 100)]
    [InlineData("hitLimit", "passed", MutantStatus.HitLimit, null, 200)]
    [InlineData("hitLimit", "failed", MutantStatus.Killed, "0:b", 200)]
    [InlineData("timeout", "failed", MutantStatus.Killed, "0:b", 200)]
    [InlineData("timeout", "hitLimit", MutantStatus.HitLimit, null, 200)]
    [InlineData("timeout", "passed", MutantStatus.Timeout, null, 300)]
    public async Task A_failing_test_wins_over_one_that_does_not_end(string a, string b, MutantStatus status, string? killer, int milliseconds)
    {
        await using CompiledTestRunner runner = Create(List("a", "b"), Coverage("a"), Coverage("b"), Run("a", a), Run("b", b));

        MutantRunResult result = await RunAsync(runner, "0:a", "0:b");

        Assert.Equal((status, killer, TimeSpan.FromMilliseconds(milliseconds)), (result.Status, result.KillingTestId, result.Duration));
        Assert.Equal(status == MutantStatus.HitLimit ? MutantRunResult.HitLimitReason(1000) : null, result.Reason);
    }

    [Theory]
    [InlineData("passed", MutantStatus.Survived)]
    [InlineData("failed", MutantStatus.Killed)]
    [InlineData("hitLimit", MutantStatus.HitLimit)]
    public async Task A_test_that_only_needs_longer_gets_the_whole_time(string second, MutantStatus status)
    {
        await using CompiledTestRunner runner = Create(List("a"), Coverage("a"), Run("a", "timeout", times: 1), Run("a", second));

        Assert.Equal(status, (await RunAsync(runner, "0:a")).Status);
    }

    [Fact]
    public async Task An_error_names_the_test_and_an_engine_that_ends_says_why()
    {
        await using (CompiledTestRunner runner = Create(List("a"), Coverage("a"), new FakeReply { Output = """{"id":$id,"error":"no memory"}""" + "\n" }))
        {
            Assert.Equal("0:a: no memory", (await Assert.ThrowsAsync<CompiledRunFailedException>(() => RunAsync(runner, "0:a"))).Message);
        }

        await using (CompiledTestRunner runner = Create(List("a"), Coverage("a"), new FakeReply { Error = "stack overflow\n", ExitCode = 3 }))
        {
            Assert.Equal("mutate-wasm-core stopped: stack overflow", (await Assert.ThrowsAsync<CompiledRunFailedException>(() => RunAsync(runner, "0:a"))).Message);
            Assert.Equal("mutate-wasm-core stopped: stack overflow", (await Assert.ThrowsAsync<CompiledRunFailedException>(
                () => runner.RunMutantAsync(7, ["0:a"], TimeSpan.FromSeconds(5), false, TestContext.Current.CancellationToken))).Message);
        }
    }

    [Fact]
    public async Task The_engine_gets_the_mutated_modules_and_a_runner_that_never_ran_can_be_disposed()
    {
        await using (CompiledTestRunner runner = Create(List("a"), Coverage("a")))
        {
            await runner.RunCoveragePassAsync(TestContext.Current.CancellationToken);
            Assert.Equal(["serve", "--root", _root, "--module", "/out/0.wasm", "--threads", "3"], Assert.Single(_core.Starts).Arguments);
        }

        await Create().DisposeAsync();
    }

    [Fact]
    public async Task Runs_do_not_come_back_to_the_callers_context()
    {
        var context = new CallersContext();
        CompiledTestRunner runner = Create(List("a"), Coverage("a"), Run("a", "passed"));

        await context.CheckAsync(() => runner.RunCoveragePassAsync(TestContext.Current.CancellationToken));
        await context.CheckAsync(() => runner.RunMutantAsync(7, ["0:a"], TimeSpan.FromSeconds(5), freshHost: false, TestContext.Current.CancellationToken));
        await context.CheckAsync(async () => await runner.DisposeAsync().ConfigureAwait(false));
    }

    private static FakeReply RunWithin(int milliseconds, string outcome) => new()
    {
        WhenInput = $"\"timeoutMs\":{milliseconds},\"mutant\":7",
        Output = $$"""{"id":$id,"outcome":"{{outcome}}","ms":600}""" + "\n",
    };

    [Theory]
    [InlineData(5000, 505)] // twice what it took, and half a second
    [InlineData(505, 505)]
    [InlineData(400, 400)] // never more than there is
    public async Task The_first_turn_of_a_test_is_a_short_one(int timeout, int turn)
    {
        await using CompiledTestRunner runner = Create(List("a"), Coverage("a"), RunWithin(turn, "failed"));
        await runner.RunCoveragePassAsync(TestContext.Current.CancellationToken);

        MutantRunResult result = await runner.RunMutantAsync(7, ["0:a"], TimeSpan.FromMilliseconds(timeout), freshHost: false, TestContext.Current.CancellationToken);

        (result.Status, result.KillingTestId).ShouldBe((MutantStatus.Killed, "0:a"));
    }

    [Fact]
    public async Task The_second_test_gets_what_the_first_one_left()
    {
        await using CompiledTestRunner runner = Create(List("a", "b"), Coverage("a"), Coverage("b"), RunWithin(505, "passed"), RunWithin(100, "failed"));
        await runner.RunCoveragePassAsync(TestContext.Current.CancellationToken);

        MutantRunResult result = await runner.RunMutantAsync(7, ["0:a", "0:b"], TimeSpan.FromMilliseconds(700), freshHost: false, TestContext.Current.CancellationToken);

        (result.Status, result.KillingTestId).ShouldBe((MutantStatus.Killed, "0:b"));
    }

    [Fact]
    public async Task A_test_that_has_no_time_left_is_not_asked_for_again()
    {
        // The engine would answer a second request with a failure.
        await using CompiledTestRunner runner = Create(List("a"), Coverage("a"), RunWithin(505, "timeout"), RunWithin(0, "failed"));
        await runner.RunCoveragePassAsync(TestContext.Current.CancellationToken);

        MutantRunResult result = await runner.RunMutantAsync(7, ["0:a"], TimeSpan.FromMilliseconds(600), freshHost: false, TestContext.Current.CancellationToken);

        (result.Status, result.Duration).ShouldBe((MutantStatus.Timeout, TimeSpan.FromMilliseconds(600)));
    }

    [Fact]
    public async Task Requests_that_wait_for_each_other_do_not_come_back_to_the_callers_context()
    {
        var context = new CallersContext();
        await using CompiledTestRunner runner = Create(List("a"), Coverage("a"), Run("a", "passed"));
        await runner.RunCoveragePassAsync(TestContext.Current.CancellationToken);

        MutantRunResult[] results = await context.CheckAsync(() => Task.WhenAll(Enumerable.Range(0, 20).Select(
            _ => runner.RunMutantAsync(7, ["0:a"], TimeSpan.FromSeconds(5), freshHost: false, TestContext.Current.CancellationToken))));

        Assert.All(results, r => r.Status.ShouldBe(MutantStatus.Survived));
    }

    [Fact]
    public async Task The_engine_ends_with_the_runner()
    {
        CompiledTestRunner runner = Create(List("a"), Coverage("a"));
        await runner.RunCoveragePassAsync(TestContext.Current.CancellationToken);
        using var engine = System.Diagnostics.Process.GetProcessById(_core.Starts.ShouldHaveSingleItem().ProcessId);

        await runner.DisposeAsync();
        await runner.DisposeAsync();

        engine.WaitForExit(30_000).ShouldBeTrue();
    }

    [Fact]
    public async Task Nothing_runs_without_options_or_tests()
    {
        Should.Throw<ArgumentNullException>(() => new CompiledTestRunner(null!)).ParamName.ShouldBe("options");
        await using CompiledTestRunner runner = Create();
        (await Should.ThrowAsync<ArgumentNullException>(() => runner.RunMutantAsync(1, null!, TimeSpan.Zero, freshHost: false, TestContext.Current.CancellationToken))).ParamName.ShouldBe("testIds");
    }

    [Fact]
    public async Task What_an_engine_says_after_its_last_answer_is_in_the_error()
    {
        await using CompiledTestRunner runner = Create(List("a"), Coverage("a"), new FakeReply { ClosesOutput = true, DelayMilliseconds = 300, Error = "stack overflow\n", ExitCode = 3 });

        (await Should.ThrowAsync<CompiledRunFailedException>(() => RunAsync(runner, "0:a"))).Message.ShouldBe("mutate-wasm-core stopped: stack overflow");
        _core.Inputs[0].ShouldStartWith("{\"id\":", Case.Sensitive); // no byte order mark
    }

    [Fact]
    public async Task An_answer_nobody_asked_for_is_passed_over()
    {
        FakeReply twice = Coverage("a");
        twice.Output += twice.Output;
        await using CompiledTestRunner runner = Create(List("a"), twice, Run("a", "failed"));

        (await RunAsync(runner, "0:a").WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken)).Status.ShouldBe(MutantStatus.Killed);
    }

    [Fact]
    public async Task Disposing_of_the_runner_ends_a_test_that_runs()
    {
        CompiledTestRunner runner = Create(List("a"), Coverage("a"), new FakeReply());
        Task<MutantRunResult> running = RunAsync(runner, "0:a");
        while (_core.Inputs.Count < 3)
        {
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }

        await runner.DisposeAsync();

        (await Should.ThrowAsync<CompiledRunFailedException>(() => running.WaitAsync(TimeSpan.FromSeconds(20)))).Message.ShouldStartWith("mutate-wasm-core stopped:", Case.Sensitive);
    }
}
