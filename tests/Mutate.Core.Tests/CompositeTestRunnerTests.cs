namespace MutateNet.Core.Tests;

public sealed class CompositeTestRunnerTests
{
    private sealed class Runner(string name, string? killer, IReadOnlyList<int>? staticCounts = null) : ITestRunner
    {
        public List<IReadOnlyList<string>> Runs { get; } = [];

        public List<int> HitLimits { get; } = [];

        public Task<CoverageResult> RunCoveragePassAsync(CancellationToken cancellationToken) =>
            Task.FromResult(new CoverageResult([new TestCoverage(name, name, true, TimeSpan.FromMilliseconds(5), [1])], [7], staticCounts));

        public Task<MutantRunResult> RunMutantAsync(int mutantId, IReadOnlyList<string> testIds, TimeSpan timeout, bool freshHost, CancellationToken cancellationToken) =>
            RunMutantAsync(mutantId, testIds, timeout, freshHost, hitLimit: 0, cancellationToken);

        public Task<MutantRunResult> RunMutantAsync(int mutantId, IReadOnlyList<string> testIds, TimeSpan timeout, bool freshHost, int hitLimit, CancellationToken cancellationToken)
        {
            Runs.Add(testIds);
            HitLimits.Add(hitLimit);
            return Task.FromResult(killer is not null && testIds.Contains(killer)
                ? new MutantRunResult(MutantStatus.Killed, killer, TimeSpan.FromMilliseconds(2))
                : new MutantRunResult(MutantStatus.Survived, null, TimeSpan.FromMilliseconds(2)));
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    [Fact]
    public async Task Tests_from_several_projects_get_unique_ids_and_run_in_their_own_project()
    {
        var first = new Runner("t", killer: null);
        var second = new Runner("t", killer: "t");
        await using ITestRunner composite = new CompositeTestRunner([first, second]);

        CoverageResult coverage = await composite.RunCoveragePassAsync(TestContext.Current.CancellationToken);
        MutantRunResult result = await composite.RunMutantAsync(1, [.. coverage.Tests.Select(t => t.TestId)], TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        Assert.Equal(["0|t", "1|t"], coverage.Tests.Select(t => t.TestId));
        Assert.Equal([7], coverage.StaticMutantIds);
        Assert.Equal(["t"], Assert.Single(first.Runs));
        Assert.Equal(["t"], Assert.Single(second.Runs));
        Assert.Equal((MutantStatus.Killed, "1|t"), (result.Status, result.KillingTestId));
        Assert.Equal(TimeSpan.FromMilliseconds(4), result.Duration);
    }

    [Fact]
    public async Task Hit_counts_of_static_mutants_add_up_and_the_hit_limit_reaches_every_project()
    {
        var first = new Runner("t", killer: null, staticCounts: [3]);
        var second = new Runner("t", killer: null, staticCounts: [4]);
        await using ITestRunner composite = new CompositeTestRunner([first, second]);

        CoverageResult coverage = await composite.RunCoveragePassAsync(TestContext.Current.CancellationToken);
        await composite.RunMutantAsync(7, [.. coverage.Tests.Select(t => t.TestId)], TimeSpan.FromSeconds(10), freshHost: false, hitLimit: 1234, TestContext.Current.CancellationToken);

        Assert.Equal([7], coverage.StaticMutantIds);
        Assert.Equal([7], coverage.StaticHitCounts);
        Assert.Equal([1234], first.HitLimits);
        Assert.Equal([1234], second.HitLimits);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task A_run_with_pauses_goes_to_every_project_and_says_who_killed(bool firstPauses, bool original)
    {
        ITestRunner first = Substitute.For<ITestRunner>(), second = Substitute.For<ITestRunner>();
        first.CanPause.Returns(firstPauses);
        foreach ((ITestRunner runner, MutantRunResult result) in ((ITestRunner, MutantRunResult)[])
            [(first, new(MutantStatus.Survived, null, TimeSpan.FromMilliseconds(3))), (second, new(MutantStatus.Killed, "t", TimeSpan.FromMilliseconds(4)))])
        {
            runner.RunWithPausesAsync(1, Arg.Is<IReadOnlyList<string>>(t => t.Single() == "t"), Arg.Any<TimeSpan>(), 50, original, Arg.Any<CancellationToken>()).Returns(result);
        }

        await using ITestRunner composite = new CompositeTestRunner([first, second]);
        MutantRunResult? found = null;
        await Should.NotThrowAsync(async () => found = await composite.RunWithPausesAsync(1, ["0|t", "1|t"], TimeSpan.FromSeconds(10), hitLimit: 50, original, TestContext.Current.CancellationToken));

        Assert.Multiple(
            () => composite.CanPause.ShouldBe(firstPauses),
            () => (found!.Status, found.KillingTestId, found.Duration).ShouldBe((MutantStatus.Killed, "1|t", TimeSpan.FromMilliseconds(7))));
    }

    [Fact]
    public async Task A_mutant_skips_the_projects_that_cannot_reach_it()
    {
        var first = new Runner("t", killer: null);
        var second = new Runner("t", killer: null);
        // Only the second runner loads the assembly that holds mutant 7.
        await using ITestRunner composite = new CompositeTestRunner([first, second], (id, index) => id != 7 || index == 1, coverageConcurrency: 1);

        CoverageResult coverage = await composite.RunCoveragePassAsync(TestContext.Current.CancellationToken);
        await composite.RunMutantAsync(7, [.. coverage.Tests.Select(t => t.TestId)], TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        await composite.RunMutantAsync(1, [.. coverage.Tests.Select(t => t.TestId)], TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        Assert.Single(first.Runs);
        Assert.Equal(2, second.Runs.Count);
    }
}
