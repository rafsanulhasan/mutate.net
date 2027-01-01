using MutateNet.Cli;
using MutateNet.Core;

namespace MutateNet.Cli.Tests;

public sealed class SolutionRunnerTests
{
    private static readonly TimeSpan s_timeout = TimeSpan.FromSeconds(1);

    private readonly ITestRunner _tests = Substitute.For<ITestRunner>();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private SolutionRun.IsolatedRunner Runner(bool testsPass = true)
    {
        _tests.RunCoveragePassAsync(Token).Returns(new CoverageResult([new TestCoverage("t", "Test", testsPass, TimeSpan.Zero, [3, 7])], []));
        _tests.FindDoubtfulVerdictsAsync(Token).Returns([3, 7]);
        return new SolutionRun.IsolatedRunner(new TestBuild("Shop.Tests"), _tests);
    }

    [Fact]
    public async Task Verdicts_in_doubt_reach_the_scheduler_of_a_solution_run()
    {
        await using SolutionRun.IsolatedRunner runner = Runner();
        await using var composite = new CompositeTestRunner([runner]);
        await runner.RunCoveragePassAsync(Token);

        IReadOnlyCollection<int> doubtful = await ShouldSucceed.NotThrowAsync(() => composite.FindDoubtfulVerdictsAsync(Token));

        doubtful.ShouldBe([3, 7]);
    }

    [Fact]
    public async Task A_test_project_that_fails_without_a_mutant_has_no_verdicts_in_doubt()
    {
        await using SolutionRun.IsolatedRunner runner = Runner(testsPass: false);
        await Should.NotThrowAsync(() => runner.RunCoveragePassAsync(Token));

        IReadOnlyCollection<int> doubtful = await runner.FindDoubtfulVerdictsAsync(Token);

        Assert.Multiple(
            () => runner.Failure.ShouldNotBeNull(),
            () => doubtful.ShouldBeEmpty(),
            () => _tests.DidNotReceive().FindDoubtfulVerdictsAsync(Arg.Any<CancellationToken>()));
    }

    [Fact]
    public async Task A_test_host_that_breaks_is_the_failure_of_its_project_only()
    {
        await using SolutionRun.IsolatedRunner runner = Runner();
        _tests.RunCoveragePassAsync(Token).Returns<CoverageResult>(_ => throw new IOException("the pipe is broken"));

        CoverageResult coverage = await ShouldSucceed.NotThrowAsync(() => runner.RunCoveragePassAsync(Token));

        Assert.Multiple(
            () => runner.Failure.ShouldBe("the pipe is broken"),
            () => coverage.Tests.ShouldBeEmpty());
    }

    [Fact]
    public async Task A_failure_that_is_not_the_test_hosts_ends_the_run()
    {
        await using SolutionRun.IsolatedRunner runner = Runner();
        _tests.RunCoveragePassAsync(Token).Returns<CoverageResult>(_ => throw new NotSupportedException("a bug"));

        await Should.ThrowAsync<NotSupportedException>(() => runner.RunCoveragePassAsync(Token));

        runner.Failure.ShouldBeNull();
    }

    [Fact]
    public async Task Stages_go_to_the_test_project()
    {
        await using SolutionRun.IsolatedRunner runner = Runner();
        TestStage[] stages = [new TestStage(["t"], TimeSpan.FromSeconds(1))];
        var expected = new StagedRunResult(new MutantRunResult(MutantStatus.Killed, "t", TimeSpan.Zero), 1, TimeSpan.FromSeconds(1));
        _tests.RunMutantInStagesAsync(3, stages, 5, Token).Returns(expected);

        (await ShouldSucceed.NotThrowAsync(() => runner.RunMutantInStagesAsync(3, stages, 5, Token))).ShouldBeSameAs(expected);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Runs_with_pauses_go_to_the_test_project(bool original)
    {
        await using SolutionRun.IsolatedRunner runner = Runner();
        string[] tests = ["t"];
        var expected = new MutantRunResult(MutantStatus.Killed, "t", TimeSpan.Zero);
        _tests.CanPause.Returns(true);
        _tests.RunWithPausesAsync(3, tests, s_timeout, 5, original, Token).Returns(expected);

        MutantRunResult result = await ShouldSucceed.NotThrowAsync(() => runner.RunWithPausesAsync(3, tests, s_timeout, 5, original, Token));

        Assert.Multiple(() => runner.CanPause.ShouldBeTrue(), () => result.ShouldBeSameAs(expected));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(5)]
    public async Task Mutants_go_to_the_test_project_with_and_without_a_hit_limit(int? hitLimit)
    {
        await using SolutionRun.IsolatedRunner runner = Runner();
        string[] tests = ["t"];
        _tests.RunMutantAsync(1, tests, s_timeout, false, Token).Returns(new MutantRunResult(MutantStatus.Killed, "without", TimeSpan.Zero));
        _tests.RunMutantAsync(1, tests, s_timeout, false, 5, Token).Returns(new MutantRunResult(MutantStatus.Killed, "with", TimeSpan.Zero));

        MutantRunResult result = await ShouldSucceed.NotThrowAsync(() => hitLimit is { } limit
            ? runner.RunMutantAsync(1, tests, s_timeout, freshHost: false, limit, Token)
            : runner.RunMutantAsync(1, tests, s_timeout, freshHost: false, Token));

        result.KillingTestId.ShouldBe(hitLimit is null ? "without" : "with");
    }

    [Fact]
    public async Task A_host_that_breaks_while_a_mutant_runs_is_told_to_the_scheduler()
    {
        await using SolutionRun.IsolatedRunner runner = Runner();
        _tests.RunMutantAsync(1, Arg.Any<IReadOnlyList<string>>(), s_timeout, false, Token).Returns<MutantRunResult>(_ => throw new InvalidOperationException("the host is gone"));

        InvalidOperationException failure = await Should.ThrowAsync<InvalidOperationException>(() => runner.RunMutantAsync(1, ["t"], s_timeout, freshHost: false, Token));

        failure.Message.ShouldBe("the host is gone");
    }
}
