using System.Collections.Concurrent;

namespace MutateNet.Core.Tests;

/// <summary>Mutants in code that runs once per process, when the runner can tell which tests reach them in a new one.</summary>
public sealed class NewProcessTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static Mutant M(int id, bool once = false) => new()
    {
        RunsOncePerProcess = once,
        Id = id,
        Key = new MutantKey((ulong)id),
        MutatorId = "arith.plus-to-minus",
        Description = "+ to -",
        FilePath = "a.cs",
        Location = new SourceLocation(id, 1, id, 6, 0, 5),
        OriginalText = "a + b",
        ReplacementText = "a - b",
    };

    private static TestCoverage T(string id, int ms, params int[] mutants) => new(id, id, Passed: true, TimeSpan.FromMilliseconds(ms), mutants) { Fingerprint = "1" };

    private static Dictionary<int, IReadOnlySet<string>> Known(params (int Mutant, string[] Tests)[] known) => known.ToDictionary(k => k.Mutant, IReadOnlySet<string> (k) => k.Tests.ToHashSet());

    private sealed class Runner(CoverageResult coverage, Func<IReadOnlyCollection<int>, IReadOnlyDictionary<int, IReadOnlySet<string>>> find) : ITestRunner
    {
        public ConcurrentDictionary<int, string> Tests { get; } = new();

        public List<int[]> Asked { get; } = [];

        public Task<CoverageResult> RunCoveragePassAsync(CancellationToken cancellationToken) => Task.FromResult(coverage);

        public async Task<IReadOnlyDictionary<int, IReadOnlySet<string>>> FindTestsInNewProcessAsync(IReadOnlyCollection<int> mutantIds, CancellationToken cancellationToken)
        {
            Asked.Add([.. mutantIds.Order()]);
            await Task.Yield();
            return find(mutantIds);
        }

        public Task<MutantRunResult> RunMutantAsync(int mutantId, IReadOnlyList<string> testIds, TimeSpan timeout, bool freshHost, CancellationToken cancellationToken)
        {
            Tests.AddOrUpdate(mutantId, string.Join(',', testIds), (_, before) => before + ";" + string.Join(',', testIds));
            return Task.FromResult(new MutantRunResult(MutantStatus.Survived, null, TimeSpan.FromMilliseconds(1)));
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    // 1 fills a cache; 2 is static by its source; 3 is reached while the process starts; 4 is ordinary code; 5 fills a cache and nothing is known about it.
    private static CoverageResult Coverage() =>
        new([T("a", 10, 1, 2), T("b", 20, 3, 4), T("c", 30, 5), T("d", 40)], StaticMutantIds: [3]) { ProcessStateMutantIds = [1, 3, 5] };

    [Fact]
    public async Task Such_a_mutant_runs_only_the_tests_that_reach_it_in_a_new_process()
    {
        Mutant[] mutants = [M(1), M(2, once: true), M(3), M(4), M(5)];
        var runner = new Runner(Coverage(), _ => Known((1, ["a", "c"]), (2, ["a", "b", "c", "d"])));

        await MutantScheduler.RunAsync(mutants, runner, new SchedulerOptions(), null, Token);

        Assert.Multiple(
            () => runner.Asked.ShouldHaveSingleItem().ShouldBe([1, 2, 5]),
            () => runner.Tests[1].ShouldBe("a,c"),
            () => runner.Tests[2].ShouldBe("a,b,c,d"),
            () => runner.Tests[3].ShouldBe("a,b,c,d"),
            () => runner.Tests[4].ShouldBe("b"),
            () => runner.Tests[5].ShouldBe("a,b,c,d"),
            () => mutants.Select(m => m.CoveringTests).ShouldBe([2, 4, 4, 1, 4]));
    }

    [Fact]
    public async Task Without_such_mutants_nobody_asks()
    {
        var runner = new Runner(new CoverageResult([T("a", 10, 1), T("b", 20)], []), _ => throw new InvalidOperationException("asked"));

        await Should.NotThrowAsync(() => MutantScheduler.RunAsync([M(1)], runner, new SchedulerOptions(), null, Token));

        runner.Tests[1].ShouldBe("a");
    }

    [Fact]
    public async Task A_verdict_is_reused_only_while_every_test_is_as_it_was()
    {
        ResultCache cache = ResultCache.Empty();
        Runner first = new(Coverage(), _ => Known((1, ["a", "c"])));
        await MutantScheduler.RunAsync([M(1)], first, new SchedulerOptions { Cache = cache }, null, Token);

        Runner same = new(Coverage(), _ => Known((1, ["a", "c"])));
        await MutantScheduler.RunAsync([M(1)], same, new SchedulerOptions { Cache = cache }, null, Token);
        // "d" did not reach the mutant, but after its change it can.
        CoverageResult changed = Coverage() with { Tests = [.. Coverage().Tests.Select(t => t.TestId == "d" ? t with { Fingerprint = "2" } : t)] };
        Runner other = new(changed, _ => Known((1, ["a", "c", "d"])));
        await MutantScheduler.RunAsync([M(1)], other, new SchedulerOptions { Cache = cache }, null, Token);

        Assert.Multiple(
            () => first.Tests[1].ShouldBe("a,c"),
            () => same.Asked.ShouldBeEmpty(),
            () => same.Tests.ShouldBeEmpty(),
            () => other.Tests[1].ShouldBe("a,c,d"));
    }

    [Fact]
    public async Task A_run_that_is_stopped_meanwhile_ends_in_order()
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        Mutant[] mutants = [M(1)];
        var runner = new Runner(Coverage(), _ =>
        {
            stop.Cancel();
            throw new OperationCanceledException(stop.Token);
        });

        SchedulerResult result = await MutantScheduler.RunAsync(mutants, runner, new SchedulerOptions(), null, stop.Token);

        Assert.Multiple(
            () => runner.Tests.ShouldBeEmpty(),
            () => result.Tested.ShouldBe(0));
    }

    [Fact]
    public async Task Any_other_error_is_not_hidden()
    {
        var runner = new Runner(Coverage(), _ => throw new InvalidOperationException("broken"));

        (await Should.ThrowAsync<InvalidOperationException>(() => MutantScheduler.RunAsync([M(1)], runner, new SchedulerOptions(), null, Token))).Message.ShouldBe("broken");
    }

    [Fact]
    public void The_stages_of_a_job_keep_their_tests()
    {
        TestCoverage[] tests = [T("a", 1), T("b", 2), T("c", 3), T("d", 4), T("e", 5)];
        var job = new MutantScheduler.Job(M(1), ["a", "b", "c", "d", "e"], TimeSpan.FromMilliseconds(15), tests, [1, 3, 5], 0, FreshHost: true);

        MutantScheduler.Job only = job.Only(new HashSet<string> { "c", "e" });

        Assert.Multiple(
            () => only.Requests(_ => true).Select(r => string.Join(',', r)).ShouldBe(["c", "e"]),
            () => only.BaselineTime.ShouldBe(TimeSpan.FromMilliseconds(8)),
            () => only.DependsOn.ShouldBe(tests),
            () => job.Only(new HashSet<string>()).ShouldBeSameAs(job),
            () => job.Only(new HashSet<string> { "a", "b", "c", "d", "e", "f" }).ShouldBeSameAs(job));
    }

    [Fact]
    public async Task With_several_test_projects_each_says_what_it_knows()
    {
        // The first knows mutant 1, the second reaches it and does not know, the third does not reach it. Nobody knows mutant 2.
        Runner knows = new(new CoverageResult([T("a", 1, 1, 2), T("b", 1)], []), _ => Known((1, ["b"])));
        Runner reaches = new(new CoverageResult([T("a", 1, 1), T("c", 1)], []), _ => Known());
        Runner not = new(new CoverageResult([T("d", 1)], []), _ => throw new InvalidOperationException("asked"));
        await using var all = new CompositeTestRunner([knows, reaches, not]);
        await all.RunCoveragePassAsync(Token);

        IReadOnlyDictionary<int, IReadOnlySet<string>> found = await all.FindTestsInNewProcessAsync([1, 2], Token);

        Assert.Multiple(
            () => found.ShouldHaveSingleItem().Key.ShouldBe(1),
            () => found[1].Order().ShouldBe(["0|b", "1|a", "1|c"]),
            () => reaches.Asked.ShouldHaveSingleItem().ShouldBe([1]));
    }

    [Fact]
    public async Task A_single_test_project_answers_itself()
    {
        Runner one = new(Coverage(), _ => Known((1, ["a"])));
        await using var all = new CompositeTestRunner([one]);

        IReadOnlyDictionary<int, IReadOnlySet<string>> found = await all.FindTestsInNewProcessAsync([1], Token);

        found[1].ShouldBe(["a"]);
    }
}
