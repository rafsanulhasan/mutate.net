namespace MutateNet.Core.Tests;

public sealed class KillConfirmationTests
{
    private static Mutant M(int id) => new()
    {
        Id = id,
        Key = default,
        MutatorId = "arith.plus-to-minus",
        Description = "+ to -",
        FilePath = "a.cs",
        Location = default,
        OriginalText = "a + b",
        ReplacementText = "a - b",
    };

    private static TestCoverage T(string id, params int[] mutants) => new(id, "Name." + id, Passed: true, TimeSpan.FromMilliseconds(5), mutants);

    /// <summary>
    /// Kills each mutant with the first of its killers that the request holds, in order; tests in <c>Broken</c> fail
    /// without any mutant too. Runs on the original code (mutant 0) are recorded.
    /// </summary>
    private sealed class Runner(CoverageResult coverage, Dictionary<int, string[]> killers) : ITestRunner
    {
        public HashSet<string> Broken { get; } = [];

        public List<(IReadOnlyList<string> Tests, bool FreshHost)> OriginalRuns { get; } = [];

        public List<(int Mutant, TimeSpan Limit, int HitLimit)> Limits { get; } = [];

        public Task<CoverageResult> RunCoveragePassAsync(CancellationToken cancellationToken) => Task.FromResult(coverage);

        public Task<MutantRunResult> RunMutantAsync(int mutantId, IReadOnlyList<string> testIds, TimeSpan timeout, bool freshHost, CancellationToken cancellationToken) =>
            RunMutantAsync(mutantId, testIds, timeout, freshHost, hitLimit: 0, cancellationToken);

        public Task<MutantRunResult> RunMutantAsync(int mutantId, IReadOnlyList<string> testIds, TimeSpan timeout, bool freshHost, int hitLimit, CancellationToken cancellationToken)
        {
            lock (Limits)
            {
                Limits.Add((mutantId, timeout, hitLimit));
            }

            if (mutantId == KillConfirmation.NoMutant)
            {
                OriginalRuns.Add((testIds, freshHost));
            }

            string? killer = testIds.FirstOrDefault(Broken.Contains)
                ?? (killers.TryGetValue(mutantId, out string[]? ks) ? ks.FirstOrDefault(testIds.Contains) : null);
            return Task.FromResult(killer is not null
                ? new MutantRunResult(MutantStatus.Killed, killer, TimeSpan.FromMilliseconds(2))
                : new MutantRunResult(MutantStatus.Survived, null, TimeSpan.FromMilliseconds(2)));
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    [Fact]
    public async Task Without_the_option_no_kill_is_checked()
    {
        Mutant[] mutants = [M(1)];
        var runner = new Runner(new CoverageResult([T("a", 1)], []), new() { [1] = ["a"] });

        SchedulerResult result = await MutantScheduler.RunAsync(mutants, runner, new SchedulerOptions(), null, TestContext.Current.CancellationToken);

        Assert.Empty(runner.OriginalRuns);
        Assert.False(mutants[0].KillConfirmed);
        Assert.Equal(0, result.ConfirmedKills);
    }

    [Fact]
    public async Task Kills_whose_test_passes_on_the_original_code_are_confirmed_in_a_fresh_process()
    {
        Mutant[] mutants = [M(1), M(2), M(3)];
        var runner = new Runner(new CoverageResult([T("a", 1, 2), T("b", 3)], []), new() { [1] = ["a"], [2] = ["a"] });

        SchedulerResult result = await MutantScheduler.RunAsync(mutants, runner, new SchedulerOptions { ConfirmKills = 2 }, null, TestContext.Current.CancellationToken);

        Assert.Equal([MutantStatus.Killed, MutantStatus.Killed, MutantStatus.Survived], mutants.Select(m => m.Status));
        Assert.Equal([true, true, false], mutants.Select(m => m.KillConfirmed));
        Assert.Equal(2, result.ConfirmedKills);
        Assert.Empty(result.FlakyTests);
        // Each killing test once per confirmation run, on the original code, in a fresh process.
        Assert.Equal(2, runner.OriginalRuns.Count);
        Assert.All(runner.OriginalRuns, r =>
        {
            Assert.Equal(["a"], r.Tests);
            Assert.True(r.FreshHost);
        });
    }

    [Fact]
    public async Task A_kill_by_a_test_that_fails_without_the_mutant_is_tested_again_without_it()
    {
        // 1: killed by the broken test "a", and also by "b". 2: killed only by "a", which is its only test.
        // 3: killed by "a" first, and by nothing else among its tests.
        Mutant[] mutants = [M(1), M(2), M(3)];
        var coverage = new CoverageResult([T("a", 1, 2, 3), T("b", 1, 3)], []);
        var runner = new Runner(coverage, new() { [1] = ["a", "b"], [2] = ["a"], [3] = ["a"] });
        runner.Broken.Add("a");

        SchedulerResult result = await MutantScheduler.RunAsync(mutants, runner, new SchedulerOptions { ConfirmKills = 1 }, null, TestContext.Current.CancellationToken);

        Assert.Equal((MutantStatus.Killed, "Name.b", true), (mutants[0].Status, mutants[0].KillingTest, mutants[0].KillConfirmed));
        Assert.Equal(MutantStatus.Survived, mutants[1].Status);
        Assert.Contains("no other test covers it", mutants[1].StatusReason, StringComparison.Ordinal);
        Assert.Equal(MutantStatus.Survived, mutants[2].Status);
        Assert.Contains("Name.a", mutants[2].StatusReason, StringComparison.Ordinal);
        Assert.Equal(["Name.a"], result.FlakyTests);
        Assert.Equal((0, 3, 2), (result.ConfirmedKills, result.RetestedKills, result.UnconfirmedKills));
    }

    [Fact]
    public async Task Each_failing_test_is_taken_out_and_the_rest_run_again()
    {
        var runner = new Runner(new CoverageResult([], []), []);
        runner.Broken.UnionWith(["a", "c"]);

        IReadOnlySet<string> failing = await KillConfirmation.FindFailingAsync(runner, ["a", "b", "c"], _ => TimeSpan.FromSeconds(1), runs: 1, TestContext.Current.CancellationToken);

        Assert.Equal(["a", "c"], failing.Order(StringComparer.Ordinal));
        Assert.Equal([["a", "b", "c"], ["b", "c"], ["b"]], runner.OriginalRuns.Select(r => r.Tests.ToArray()));
    }

    [Theory]
    [InlineData(LoopDetection.HitLimit, true, 1000, 60)]
    [InlineData(LoopDetection.HitLimit, false, 0, 1)] // hits that are not counted have no limit
    [InlineData(LoopDetection.Both, true, 1000, 1)]
    [InlineData(LoopDetection.Timeout, true, 0, 1)]
    public async Task Only_runs_with_a_hit_limit_get_the_long_time_limit_behind_it(LoopDetection detection, bool counted, int hitLimit, int seconds)
    {
        Mutant[] mutants = [M(1)];
        TestCoverage a = T("a", 1) with { HitCounts = counted ? [1] : null, Duration = TimeSpan.Zero };
        TestCoverage b = T("b", 1) with { HitCounts = counted ? [1] : null, Duration = TimeSpan.Zero };
        var runner = new Runner(new CoverageResult([a, b], []), new() { [1] = ["a", "b"] });
        runner.Broken.Add("a");

        await MutantScheduler.RunAsync(mutants, runner, new SchedulerOptions
        {
            ConfirmKills = 1,
            LoopDetection = detection,
            TimeoutBase = TimeSpan.FromSeconds(1),
            SafetyTimeLimit = TimeSpan.FromSeconds(60),
        }, null, TestContext.Current.CancellationToken);

        TimeSpan limit = TimeSpan.FromSeconds(seconds);
        // The original code, which has no hit limit, runs between the mutant's two runs.
        Assert.Equal([(1, limit, hitLimit), (0, TimeSpan.FromSeconds(1), 0), (1, limit, hitLimit)], runner.Limits);
    }

    [Fact]
    public void By_default_a_mutant_with_a_hit_limit_keeps_its_normal_time_limit() =>
        Assert.Equal(TimeSpan.FromSeconds(8), new SchedulerOptions().TimeLimit(TimeSpan.FromSeconds(2), hitLimited: true));

    [Theory]
    [InlineData(5, 5)]
    [InlineData(4, 5)]
    [InlineData(6, 6)]
    public void The_long_time_limit_never_shortens_the_normal_one(int safety, int expected) =>
        Assert.Equal(TimeSpan.FromSeconds(expected), new SchedulerOptions
        {
            LoopDetection = LoopDetection.HitLimit,
            TimeoutBase = TimeSpan.FromSeconds(2),
            SafetyTimeLimit = TimeSpan.FromSeconds(safety),
        }.TimeLimit(TimeSpan.FromSeconds(2), hitLimited: true));
}
