namespace MutateNet.Core.Tests;

public sealed class TestOrderTests
{
    private static readonly SchedulerOptions s_options = new() { Concurrency = 1 };

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static TimeSpan Ms(double ms) => TimeSpan.FromMilliseconds(ms);

    private static Mutant M(int id, string file = "a.cs", bool once = false) => new()
    {
        RunsOncePerProcess = once,
        Id = id,
        Key = default,
        MutatorId = "arith.plus-to-minus",
        Description = "+ to -",
        FilePath = file,
        Location = default,
        OriginalText = "a + b",
        ReplacementText = "a - b",
    };

    private static TestCoverage T(string id, double ms, params int[] mutants) => new(id, id, Passed: true, Ms(ms), mutants);

    private static MutantScheduler.Job Job(int[] stages, bool fresh, params TestCoverage[] tests) =>
        new(M(1), [.. tests.Select(t => t.TestId)], Ms(tests.Sum(t => t.Duration.TotalMilliseconds)), tests, stages, HitLimit: 0, fresh);

    private static string Show(MutantScheduler.Job job)
    {
        IEnumerable<string> stages = job.Stages.Select((end, i) => string.Join(',', job.TestIds.Take(end).Skip(i == 0 ? 0 : job.Stages[i - 1])));
        job.Covering.Select(t => t.TestId).ShouldBe(job.TestIds);
        return string.Join(" | ", stages);
    }

    private static readonly TestCoverage[] s_five = [T("a", 1), T("b", 2), T("c", 30), T("d", 40), T("e", 500)];

    [Theory]
    [InlineData("a", "a | b | c,d | e")]
    [InlineData("b", "b | a | c,d | e")]
    [InlineData("d", "d | a,b | c | e")]
    [InlineData("e", "e | a,b | c,d")]
    public void The_test_that_killed_before_goes_first(string killer, string expected) =>
        Show(new TestOrder(Ms(9)).Arrange(Job([2, 4, 5], fresh: false, s_five), killer)).ShouldBe(expected);

    [Fact]
    public void A_killer_that_is_not_among_the_tests_or_is_the_only_one_changes_nothing()
    {
        var order = new TestOrder(Ms(9));
        MutantScheduler.Job job = Job([2, 4, 5], fresh: false, s_five);
        MutantScheduler.Job single = Job([1], fresh: false, s_five[0]);

        Assert.Multiple(
            () => order.Arrange(job, "gone").ShouldBeSameAs(job),
            () => order.Arrange(job, null).ShouldBeSameAs(job),
            () => order.Arrange(single, "a").ShouldBeSameAs(single));
    }

    [Fact]
    public void Tests_that_killed_in_the_same_file_go_first_the_most_deadly_three()
    {
        var order = new TestOrder(Ms(1));
        TestCoverage[] tests = [T("a", 1), T("b", 2), T("c", 3), T("d", 4), T("e", 5), T("f", 900)];
        foreach (string killer in (string[])["e", "e", "e", "d", "d", "b", "c", "b"])
        {
            order.Killed("a.cs", killer, Ms(1000));
        }

        order.Killed("other.cs", "f", Ms(1_000_000));

        // The three with the most kills, still the fastest first; c killed only once, and f in another file.
        Show(order.Arrange(Job([1, 3, 6], fresh: true, tests), null)).ShouldBe("b,d,e | a | c | f");
    }

    [Fact]
    public void A_slow_test_goes_first_only_when_its_share_of_the_kills_is_worth_its_time()
    {
        MutantScheduler.Job job = Job([2, 4, 5], fresh: false, s_five);
        var rarely = new TestOrder(Ms(9));
        var often = new TestOrder(Ms(9));
        for (int i = 0; i < 10; i++)
        {
            rarely.Killed("a.cs", i == 0 ? "e" : "a", Ms(1000));
            often.Killed("a.cs", i < 6 ? "e" : "a", Ms(1000));
        }

        Assert.Multiple(
            // 500 + 9 ms against a tenth of 1,000 ms, and then against six tenths. Test a is in the first stage anyway.
            () => rarely.Arrange(job, null).ShouldBeSameAs(job),
            () => Show(often.Arrange(job, null)).ShouldBe("e | a,b | c,d"));
    }

    [Fact]
    public void The_request_a_likely_killer_costs_counts_too()
    {
        MutantScheduler.Job job = Job([2, 4, 5], fresh: false, s_five);
        TestOrder Order(double overhead)
        {
            var order = new TestOrder(Ms(overhead));
            order.Killed("a.cs", "c", Ms(100));
            return order;
        }

        Assert.Multiple(
            () => Show(Order(69).Arrange(job, null)).ShouldBe("c | a,b | d | e"),
            () => Order(70).Arrange(job, null).ShouldBeSameAs(job));
    }

    [Fact]
    public void In_a_fresh_process_a_quarter_of_all_the_tests_time_stands_for_the_usual_kill()
    {
        // 573 ms in all, so a test that killed every time may take 143 ms with its request.
        var order = new TestOrder(Ms(9));
        order.Killed("a.cs", "a", Ms(1));
        var slow = new TestOrder(Ms(9));
        slow.Killed("a.cs", "e", Ms(100_000));
        MutantScheduler.Job job = Job([2, 4, 5], fresh: true, s_five);

        Assert.Multiple(
            () => Show(order.Arrange(job, null)).ShouldBe("a | b | c,d | e"),
            () => slow.Arrange(job, null).ShouldBeSameAs(job));
    }

    [Fact]
    public void With_a_single_stage_nothing_is_put_in_front()
    {
        var order = new TestOrder(Ms(9));
        order.Killed("a.cs", "c", Ms(1000));
        MutantScheduler.Job job = Job([5], fresh: true, s_five);

        order.Arrange(job, null).ShouldBeSameAs(job);
    }

    [Fact]
    public void The_tests_near_a_mutant_reach_others_of_its_file()
    {
        Mutant[] mutants = [M(1), M(2), M(3, once: true), M(4), M(5, "b.cs"), M(6)];
        var covering = new Dictionary<int, List<TestCoverage>>
        {
            [1] = [T("a", 1), T("b", 1)],
            [2] = [T("b", 1), T("c", 1)],
            [3] = [T("d", 1)],
            [4] = [T("a", 1), T("e", 1), T("f", 1)],
            [5] = [T("g", 1)],
        };

        Func<string, IReadOnlySet<string>> near = TestOrder.TestsNear(mutants, covering, tests: 5, m => m.RunsOncePerProcess);

        Assert.Multiple(
            // Mutant 3 runs once per process, more than half of the tests reach mutant 4, and nothing reaches 6.
            () => near("a.cs").Order().ShouldBe(["a", "b", "c"]),
            () => near("a.cs").ShouldBeSameAs(near("a.cs")),
            () => near("b.cs").ShouldBe(["g"]),
            () => near("c.cs").ShouldBeEmpty());
    }

    /// <summary>Kills a mutant with the test listed for it, and says once that the verdicts of <paramref name="doubtful"/> are in doubt.</summary>
    private sealed class Runner(CoverageResult coverage, Dictionary<int, string> killers, params int[] doubtful) : ITestRunner
    {
        public List<(int Mutant, string Tests)> Runs { get; } = [];

        public List<(int Mutant, string Stages, TimeSpan[] Limits, int HitLimit)> Staged { get; } = [];

        public Task<CoverageResult> RunCoveragePassAsync(CancellationToken cancellationToken) => Task.FromResult(coverage);

        private MutantRunResult Judge(int mutant, IReadOnlyList<string> tests) => killers.GetValueOrDefault(mutant) is { } killer && tests.Contains(killer)
            ? new MutantRunResult(MutantStatus.Killed, killer, Ms(1000))
            : new MutantRunResult(MutantStatus.Survived, null, Ms(10));

        public Task<MutantRunResult> RunMutantAsync(int mutantId, IReadOnlyList<string> testIds, TimeSpan timeout, bool freshHost, CancellationToken cancellationToken)
        {
            Runs.Add((mutantId, string.Join(',', testIds)));
            return Task.FromResult(Judge(mutantId, testIds));
        }

        public Task<StagedRunResult> RunMutantInStagesAsync(int mutantId, IReadOnlyList<TestStage> stages, int hitLimit, CancellationToken cancellationToken)
        {
            Staged.Add((mutantId, string.Join(" | ", stages.Select(s => string.Join(',', s.TestIds))), [.. stages.Select(s => s.Timeout)], hitLimit));
            int ran = 1;
            while (ran < stages.Count && Judge(mutantId, stages[ran - 1].TestIds).Status == MutantStatus.Survived)
            {
                ran++;
            }

            return Task.FromResult(new StagedRunResult(
                mutantId == 9 ? new MutantRunResult(MutantStatus.Timeout, null, Ms(7000)) : Judge(mutantId, stages[ran - 1].TestIds), ran, stages[ran - 1].Timeout));
        }

        public Task<IReadOnlyCollection<int>> FindDoubtfulVerdictsAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyCollection<int>>(doubtful);

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private static CoverageResult Coverage(params TestCoverage[] tests) => new(tests, []) { RunOverhead = Ms(9) };

    [Fact]
    public async Task A_mutant_that_needs_a_fresh_process_runs_the_tests_of_its_file_first_in_stages()
    {
        Mutant[] mutants = [M(1, once: true), M(2), M(3, "b.cs")];
        var runner = new Runner(
            Coverage(T("fast", 1, 1, 3), T("other", 2, 3), T("near", 30, 2), T("slow", 400), T("near too", 500, 2)),
            new() { [1] = "near" });
        var timings = new RunTimings();

        await MutantScheduler.RunAsync(mutants, runner, new SchedulerOptions { Concurrency = 1, Timings = timings }, null, Token);

        (int mutant, string stages, TimeSpan[] limits, int hitLimit) = runner.Staged.ShouldHaveSingleItem();
        Assert.Multiple(
            () => (mutant, stages, hitLimit).ShouldBe((1, "near | near too | fast,other | slow", 0)),
            // (its tests + 9 ms) x 1.5 + 5 s
            () => limits.ShouldBe([Ms(5058.5), Ms(5763.5), Ms(5018), Ms(5613.5)]),
            () => (mutants[0].Status, mutants[0].KillingTest, mutants[0].TestMilliseconds).ShouldBe((MutantStatus.Killed, "near", 1000)),
            () => timings["stages skipped"].ShouldBe(new TimingEntry("stages skipped", Ms(903), 3, Ms(903))));
    }

    [Fact]
    public async Task Without_other_tests_of_its_file_the_fastest_go_first()
    {
        Mutant[] mutants = [M(1, once: true), M(2, "b.cs")];
        var runner = new Runner(Coverage(T("slow", 400, 1), T("fast", 1, 2)), []);

        await MutantScheduler.RunAsync(mutants, runner, s_options, null, Token);

        runner.Staged.ShouldHaveSingleItem().Stages.ShouldBe("fast | slow");
        mutants[0].Status.ShouldBe(MutantStatus.Survived);
    }

    [Fact]
    public async Task The_limit_that_was_exceeded_is_the_one_of_its_stage()
    {
        Mutant[] mutants = [M(9, once: true)];
        var runner = new Runner(Coverage(T("fast", 1, 9), T("slow", 401)), []);

        await MutantScheduler.RunAsync(mutants, runner, s_options, null, Token);

        (mutants[0].Status, mutants[0].StatusReason).ShouldBe((MutantStatus.Survived, "A limit stopped it at first, but with higher limits every test passed. Did not finish within 5615 ms."));
    }

    [Fact]
    public async Task A_mutant_tested_later_starts_with_what_killed_the_ones_before()
    {
        Mutant[] mutants = [M(1), M(2)];
        var runner = new Runner(Coverage(T("fast", 1, 1, 2), T("mid", 100, 1, 2), T("slow", 400, 1, 2)), new() { [1] = "slow", [2] = "slow" });

        await MutantScheduler.RunAsync(mutants, runner, s_options, null, Token);

        runner.Runs.ShouldBe([(1, "fast"), (1, "mid"), (1, "slow"), (2, "slow")]);
    }

    [Fact]
    public async Task A_verdict_in_doubt_starts_with_the_test_that_killed()
    {
        Mutant[] mutants = [M(1), M(2)];
        var runner = new Runner(Coverage(T("fast", 1, 1, 2), T("slow", 400, 1, 2)), new() { [1] = "slow" }, doubtful: [1, 2]);

        await MutantScheduler.RunAsync(mutants, runner, new SchedulerOptions { Concurrency = 1, MaxTestStages = 1 }, null, Token);

        // The survivor has no such test.
        runner.Runs.ShouldBe([(1, "fast,slow"), (2, "fast,slow"), (1, "slow"), (2, "fast,slow")]);
    }

    [Fact]
    public async Task A_runner_without_stages_runs_all_the_tests_at_once()
    {
        ITestRunner runner = new Plain();

        StagedRunResult result = await runner.RunMutantInStagesAsync(4, [new TestStage(["a", "b"], Ms(10)), new TestStage(["c"], Ms(5))], hitLimit: 3, Token);

        result.ShouldBe(new StagedRunResult(new MutantRunResult(MutantStatus.Killed, "4 a,b,c True 15", Ms(1)), 2, Ms(15)));
        (await Should.ThrowAsync<ArgumentNullException>(() => runner.RunMutantInStagesAsync(4, null!, 0, Token))).ParamName.ShouldBe("stages");
    }

    private sealed class Plain : ITestRunner
    {
        public Task<CoverageResult> RunCoveragePassAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<MutantRunResult> RunMutantAsync(int mutantId, IReadOnlyList<string> testIds, TimeSpan timeout, bool freshHost, CancellationToken cancellationToken) =>
            Task.FromResult(new MutantRunResult(MutantStatus.Killed, $"{mutantId} {string.Join(',', testIds)} {freshHost} {timeout.TotalMilliseconds}", Ms(1)));

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    [Fact]
    public async Task Each_project_of_several_runs_its_own_stages()
    {
        var first = new Runner(Coverage(), []);
        var second = new Runner(Coverage(), new() { [1] = "y|z" });
        await using var composite = new CompositeTestRunner([first, second]);

        StagedRunResult killed = await composite.RunMutantInStagesAsync(1, [new(["0|a"], Ms(1)), new(["1|x", "0|b"], Ms(2)), new(["1|y|z"], Ms(3))], hitLimit: 8, Token);
        StagedRunResult survived = await composite.RunMutantInStagesAsync(2, [new(["0|a"], Ms(1)), new(["1|x"], Ms(2))], hitLimit: 8, Token);

        Assert.Multiple(
            () => killed.ShouldBe(new StagedRunResult(new MutantRunResult(MutantStatus.Killed, "1|y|z", Ms(1010)), 3, Ms(3))),
            () => survived.ShouldBe(new StagedRunResult(new MutantRunResult(MutantStatus.Survived, null, Ms(20)), 2, Ms(2))),
            () => (first.Staged[0].Stages, first.Staged[0].HitLimit).ShouldBe(("a | b", 8)),
            () => first.Staged[0].Limits.ShouldBe([Ms(1), Ms(2)]),
            () => second.Staged[0].Stages.ShouldBe("x | y|z"));
    }

    [Fact]
    public async Task A_project_that_cannot_reach_the_mutant_runs_no_stage_and_a_single_one_keeps_its_ids()
    {
        var first = new Runner(Coverage(), []);
        var second = new Runner(Coverage(), []);
        await using var composite = new CompositeTestRunner([first, second], (_, runner) => runner == 1);
        await using var single = new CompositeTestRunner([first]);

        await composite.RunMutantInStagesAsync(1, [new(["0|a"], Ms(1)), new(["1|x"], Ms(2))], hitLimit: 0, Token);
        first.Staged.ShouldBeEmpty();
        await single.RunMutantInStagesAsync(1, [new(["0|a"], Ms(1))], hitLimit: 0, Token);

        Assert.Multiple(
            () => second.Staged.ShouldHaveSingleItem().Stages.ShouldBe("x"),
            () => first.Staged.ShouldHaveSingleItem().Stages.ShouldBe("0|a"));
        (await Should.ThrowAsync<ArgumentNullException>(() => composite.RunMutantInStagesAsync(1, null!, 0, Token))).ParamName.ShouldBe("stages");
    }
}
