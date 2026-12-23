namespace MutateNet.Core.Tests;

public sealed class CompositeTestRunnerEdgeTests
{
    /// <summary>A runner that gives fixed answers and records what it was asked.</summary>
    private sealed class Runner(CoverageResult coverage) : ITestRunner
    {
        public Func<Task> DuringCoverage { get; init; } = () => Task.CompletedTask;

        public MutantRunResult Result { get; init; } = new(MutantStatus.Survived, null, TimeSpan.Zero);

        public int[] Doubtful { get; init; } = [];

        public List<(string[] Tests, TimeSpan Timeout, bool FreshHost, int HitLimit)> Runs { get; } = [];

        public bool Disposed { get; private set; }

        public async Task<CoverageResult> RunCoveragePassAsync(CancellationToken cancellationToken)
        {
            await DuringCoverage();
            return coverage;
        }

        public Task<MutantRunResult> RunMutantAsync(int mutantId, IReadOnlyList<string> testIds, TimeSpan timeout, bool freshHost, CancellationToken cancellationToken) =>
            RunMutantAsync(mutantId, testIds, timeout, freshHost, hitLimit: 0, cancellationToken);

        public Task<MutantRunResult> RunMutantAsync(int mutantId, IReadOnlyList<string> testIds, TimeSpan timeout, bool freshHost, int hitLimit, CancellationToken cancellationToken)
        {
            Runs.Add(([.. testIds], timeout, freshHost, hitLimit));
            return Task.FromResult(Result);
        }

        public Task<IReadOnlyCollection<int>> FindDoubtfulVerdictsAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyCollection<int>>(Doubtful);

        public ValueTask DisposeAsync()
        {
            Disposed = true;
            return ValueTask.CompletedTask;
        }
    }

    private static TestCoverage T(string id) => new(id, id, Passed: true, TimeSpan.FromMilliseconds(5), [1]);

    private static CoverageResult Coverage(params string[] tests) => new([.. tests.Select(T)], []);

    private static TimeSpan S(double seconds) => TimeSpan.FromSeconds(seconds);

    [Fact]
    public async Task One_project_keeps_its_own_ids()
    {
        CoverageResult coverage = Coverage("a|b");
        var runner = new Runner(coverage) { Result = new MutantRunResult(MutantStatus.Killed, "a|b", S(1)) };
        await using var composite = new CompositeTestRunner([runner]);

        Assert.Same(coverage, await composite.RunCoveragePassAsync(TestContext.Current.CancellationToken));
        Assert.Same(runner.Result, await composite.RunMutantAsync(1, ["a|b"], S(9), freshHost: true, hitLimit: 7, TestContext.Current.CancellationToken));
        (string[] tests, TimeSpan timeout, bool fresh, int hitLimit) = Assert.Single(runner.Runs);
        Assert.Equal(["a|b"], tests);
        Assert.Equal((S(9), true, 7), (timeout, fresh, hitLimit));
    }

    [Fact]
    public async Task What_the_projects_measured_adds_up()
    {
        var first = new CoverageResult([T("a")], [9, 7, 8], [4, 5]) // one count short
        {
            Discovered = 10,
            RunOverhead = S(1),
            HostCpuUtilization = 0.25,
            ProcessStateMutantIds = [1, 2],
        };
        var second = new CoverageResult([T("b"), T("c")], [7], [int.MaxValue])
        {
            Discovered = 0, // no filter there, so its tests are what it found
            RunOverhead = S(2),
            HostCpuUtilization = 0.5,
            ProcessStateMutantIds = [2, 3],
        };
        await using var composite = new CompositeTestRunner([new Runner(first), new Runner(second)]);

        CoverageResult both = await composite.RunCoveragePassAsync(TestContext.Current.CancellationToken);

        Assert.Equal(["0|a", "1|b", "1|c"], both.Tests.Select(t => t.TestId));
        Assert.Equal([7, 8, 9], both.StaticMutantIds);
        Assert.Equal([int.MaxValue, 0, 4], both.StaticHitCounts);
        Assert.Equal(12, both.Discovered);
        Assert.Equal(S(3), both.RunOverhead);
        Assert.Equal(0.75, both.HostCpuUtilization);
        Assert.Equal([1, 2, 3], both.ProcessStateMutantIds);
    }

    [Fact]
    public async Task What_no_project_measured_stays_unknown()
    {
        CoverageResult measured = Coverage("a") with { HostCpuUtilization = 0.5 };
        await using var composite = new CompositeTestRunner([new Runner(measured), new Runner(Coverage("b"))]);

        CoverageResult both = await composite.RunCoveragePassAsync(TestContext.Current.CancellationToken);

        Assert.Equal(0, both.Discovered); // no filter anywhere
        Assert.Null(both.StaticHitCounts);
        Assert.Null(both.HostCpuUtilization);
        Assert.Empty(both.ProcessStateMutantIds);
    }

    [Fact]
    public async Task The_coverage_passes_run_together_unless_limited()
    {
        // Every pass waits for the other two: one at a time, they would never meet.
        using var all = new CountdownEvent(3);
        var met = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Runner Meeting() => new(Coverage("t"))
        {
            DuringCoverage = () =>
            {
                if (all.Signal())
                {
                    met.SetResult();
                }

                return met.Task.WaitAsync(TimeSpan.FromSeconds(20));
            },
        };
        await using var together = new CompositeTestRunner([Meeting(), Meeting(), Meeting()]);
        await together.RunCoveragePassAsync(TestContext.Current.CancellationToken);

        int running = 0, most = 0;
        Runner Alone() => new(Coverage("t"))
        {
            DuringCoverage = async () =>
            {
                most = Math.Max(most, Interlocked.Increment(ref running));
                await Task.Yield();
                Interlocked.Decrement(ref running);
            },
        };
        await using var inTurn = new CompositeTestRunner([.. Enumerable.Range(0, 20).Select(_ => Alone())], coverageConcurrency: 1);
        await inTurn.RunCoveragePassAsync(TestContext.Current.CancellationToken);
        Assert.Equal(1, most);
    }

    [Fact]
    public async Task Each_project_gets_the_time_the_ones_before_left_and_at_least_a_second()
    {
        Runner[] runners = [.. new[] { 3.0, 6.5, 1.0 }.Select(s => new Runner(Coverage()) { Result = new MutantRunResult(MutantStatus.Survived, null, S(s)) })];
        await using var composite = new CompositeTestRunner(runners);

        // An id may hold the separator itself.
        MutantRunResult result = await composite.RunMutantAsync(1, ["2|c", "0|a|b", "1|b"], S(10), freshHost: true, hitLimit: 5, TestContext.Current.CancellationToken);

        Assert.Equal(new MutantRunResult(MutantStatus.Survived, null, S(10.5)), result);
        Assert.Equal([S(10), S(7), S(1)], runners.Select(r => Assert.Single(r.Runs).Timeout));
        Assert.Equal(["a|b"], runners[0].Runs[0].Tests);
        Assert.All(runners, r => Assert.True(r.Runs[0].FreshHost));
    }

    [Fact]
    public async Task A_timeout_in_one_project_ends_the_run_without_a_killing_test()
    {
        var first = new Runner(Coverage()) { Result = new MutantRunResult(MutantStatus.Timeout, null, S(4), "too slow") };
        var second = new Runner(Coverage());
        await using var composite = new CompositeTestRunner([first, second]);

        MutantRunResult result = await composite.RunMutantAsync(1, ["0|a", "1|b"], S(3), freshHost: false, TestContext.Current.CancellationToken);

        Assert.Equal(first.Result, result);
        Assert.Empty(second.Runs);
    }

    [Fact]
    public async Task Without_tests_a_mutant_survives()
    {
        await using var composite = new CompositeTestRunner([new Runner(Coverage()), new Runner(Coverage())]);

        Assert.Equal(
            new MutantRunResult(MutantStatus.Survived, null, TimeSpan.Zero),
            await composite.RunMutantAsync(1, [], S(1), freshHost: false, TestContext.Current.CancellationToken));
        Assert.Equal("testIds", (await Assert.ThrowsAsync<ArgumentNullException>(
            () => composite.RunMutantAsync(1, null!, S(1), freshHost: false, TestContext.Current.CancellationToken))).ParamName);
    }

    [Fact]
    public async Task Doubts_and_disposal_reach_every_project()
    {
        var first = new Runner(Coverage()) { Doubtful = [5, 2] };
        var second = new Runner(Coverage()) { Doubtful = [3, 5] };
        var composite = new CompositeTestRunner([first, second]);

        Assert.Equal([2, 3, 5], await composite.FindDoubtfulVerdictsAsync(TestContext.Current.CancellationToken));

        await composite.DisposeAsync();
        Assert.True(first.Disposed);
        Assert.True(second.Disposed);
    }
}
