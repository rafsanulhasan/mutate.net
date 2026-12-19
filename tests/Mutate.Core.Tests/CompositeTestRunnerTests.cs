namespace MutateNet.Core.Tests;

public sealed class CompositeTestRunnerTests
{
    private sealed class Runner(string name, string? killer) : ITestRunner
    {
        public List<IReadOnlyList<string>> Runs { get; } = [];

        public Task<CoverageResult> RunCoveragePassAsync(CancellationToken cancellationToken) =>
            Task.FromResult(new CoverageResult([new TestCoverage(name, name, true, TimeSpan.FromMilliseconds(5), [1])], [7]));

        public Task<MutantRunResult> RunMutantAsync(int mutantId, IReadOnlyList<string> testIds, TimeSpan timeout, bool freshHost, CancellationToken cancellationToken)
        {
            Runs.Add(testIds);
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
}
