using MutateNet.Cli;
using MutateNet.Core;

namespace MutateNet.Cli.Tests;

public sealed class SolutionRunnerTests
{
    [Fact]
    public async Task Verdicts_in_doubt_reach_the_scheduler_of_a_solution_run()
    {
        await using var runner = new SolutionRun.IsolatedRunner(new TestBuild("Shop.Tests"), new BrokenHostRunner(testsPass: true));
        await using var composite = new CompositeTestRunner([runner]);

        await runner.RunCoveragePassAsync(TestContext.Current.CancellationToken);

        Assert.Equal([3, 7], await composite.FindDoubtfulVerdictsAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task A_test_project_that_fails_without_a_mutant_has_no_verdicts_in_doubt()
    {
        await using var runner = new SolutionRun.IsolatedRunner(new TestBuild("Shop.Tests"), new BrokenHostRunner(testsPass: false));

        await runner.RunCoveragePassAsync(TestContext.Current.CancellationToken);

        Assert.NotNull(runner.Failure);
        Assert.Empty(await runner.FindDoubtfulVerdictsAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Mutants_go_to_the_test_project_with_and_without_a_hit_limit()
    {
        await using var runner = new SolutionRun.IsolatedRunner(new TestBuild("Shop.Tests"), new BrokenHostRunner(testsPass: true));

        Assert.Equal("t", (await runner.RunMutantAsync(1, ["t"], TimeSpan.FromSeconds(1), freshHost: false, TestContext.Current.CancellationToken)).KillingTestId);
        Assert.Equal("t", (await runner.RunMutantAsync(1, ["t"], TimeSpan.FromSeconds(1), freshHost: false, hitLimit: 5, TestContext.Current.CancellationToken)).KillingTestId);
    }

    private sealed class BrokenHostRunner(bool testsPass) : ITestRunner
    {
        public Task<CoverageResult> RunCoveragePassAsync(CancellationToken cancellationToken) =>
            Task.FromResult(new CoverageResult([new TestCoverage("t", "Test", testsPass, TimeSpan.Zero, [3, 7])], []));

        public Task<MutantRunResult> RunMutantAsync(int mutantId, IReadOnlyList<string> testIds, TimeSpan timeout, bool freshHost, CancellationToken cancellationToken) =>
            Task.FromResult(new MutantRunResult(MutantStatus.Killed, "t", TimeSpan.Zero));

        public Task<IReadOnlyCollection<int>> FindDoubtfulVerdictsAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyCollection<int>>([3, 7]);

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
