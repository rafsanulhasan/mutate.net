namespace MutateNet.Core;

/// <summary>
/// Presents several test runners (one per test project) as one. Test ids are prefixed with the runner's index
/// so they stay unique; a mutant runs each project's covering tests in turn and stops at the first kill.
/// </summary>
/// <param name="runners">The runners, one per test project.</param>
/// <param name="canReach">
/// For a solution run, where each runner holds only some of the mutated assemblies: whether runner <c>index</c> can
/// reach mutant <c>id</c> at all. A mutant that every test must run against (static code) then skips the runners
/// that do not load its assembly. Null: every runner can reach every mutant.
/// </param>
/// <param name="coverageConcurrency">How many runners run their coverage pass at once (0: all of them).</param>
public sealed class CompositeTestRunner(IReadOnlyList<ITestRunner> runners, Func<int, int, bool>? canReach = null, int coverageConcurrency = 0) : ITestRunner
{
    private const char Separator = '|';
    private CoverageResult[] _coverage = [];

    /// <inheritdoc />
    public async Task<CoverageResult> RunCoveragePassAsync(CancellationToken cancellationToken)
    {
        await OffContext.Leave();
        if (runners.Count == 1)
        {
            return await runners[0].RunCoveragePassAsync(cancellationToken);
        }

        using var gate = new SemaphoreSlim(coverageConcurrency > 0 ? coverageConcurrency : runners.Count);
        CoverageResult[] results = await Task.WhenAll(runners.Select(async r =>
        {
            await gate.WaitAsync(cancellationToken);
            try
            {
                return await r.RunCoveragePassAsync(cancellationToken);
            }
            finally
            {
                gate.Release();
            }
        }));
        _coverage = results;
        var tests = new List<TestCoverage>();
        var staticIds = new SortedDictionary<int, int>();
        bool counted = false;
        for (int i = 0; i < results.Length; i++)
        {
            tests.AddRange(results[i].Tests.Select(t => t with { TestId = $"{i}{Separator}{t.TestId}" }));
            IReadOnlyList<int> ids = results[i].StaticMutantIds;
            IReadOnlyList<int>? counts = results[i].StaticHitCounts;
            counted |= counts is not null;
            for (int j = 0; j < ids.Count; j++)
            {
                int count = counts is not null && j < counts.Count ? counts[j] : 0;
                staticIds[ids[j]] = (int)Math.Min(int.MaxValue, (long)staticIds.GetValueOrDefault(ids[j]) + count);
            }
        }

        return new CoverageResult(tests, [.. staticIds.Keys], counted ? [.. staticIds.Values] : null)
        {
            // A project the filter left empty still counts what it found, so "matches none" names every test.
            Discovered = results.Any(r => r.Discovered > 0) ? results.Sum(r => r.Discovered > 0 ? r.Discovered : r.Tests.Count) : 0,
            ProcessStateMutantIds = [.. results.SelectMany(r => r.ProcessStateMutantIds).Distinct()],
            // A mutant runs each project's tests in turn, so it pays every project's overhead.
            RunOverhead = results.Aggregate(TimeSpan.Zero, (sum, r) => sum + r.RunOverhead),
            // The passes may run side by side, so their shares of the machine add up; unknown if any is unknown.
            HostCpuUtilization = results.Aggregate((double?)0, (sum, r) => sum + r.HostCpuUtilization),
        };
    }

    /// <inheritdoc />
    public Task<MutantRunResult> RunMutantAsync(int mutantId, IReadOnlyList<string> testIds, TimeSpan timeout, bool freshHost, CancellationToken cancellationToken) =>
        RunMutantAsync(mutantId, testIds, timeout, freshHost, hitLimit: 0, cancellationToken);

    /// <inheritdoc />
    public Task<MutantRunResult> RunMutantAsync(int mutantId, IReadOnlyList<string> testIds, TimeSpan timeout, bool freshHost, int hitLimit, CancellationToken cancellationToken) =>
        EachAsync(mutantId, testIds, timeout, (runner, ids, limit) => runner.RunMutantAsync(mutantId, ids, limit, freshHost, hitLimit, cancellationToken));

    /// <inheritdoc />
    public Task<MutantRunResult> LookAgainAsync(int mutantId, IReadOnlyList<string> testIds, TimeSpan timeout, bool freshHost, int hitLimit, CancellationToken cancellationToken) =>
        EachAsync(mutantId, testIds, timeout, (runner, ids, limit) => runner.LookAgainAsync(mutantId, ids, limit, freshHost, hitLimit, cancellationToken));

    /// <inheritdoc />
    public bool CanPause => runners.Any(r => r.CanPause);

    /// <inheritdoc />
    public Task<MutantRunResult> RunWithPausesAsync(int mutantId, IReadOnlyList<string> testIds, TimeSpan timeout, int hitLimit, bool original, CancellationToken cancellationToken) =>
        EachAsync(mutantId, testIds, timeout, (runner, ids, limit) => runner.RunWithPausesAsync(mutantId, ids, limit, hitLimit, original, cancellationToken));

    private async Task<MutantRunResult> EachAsync(int mutantId, IReadOnlyList<string> testIds, TimeSpan timeout, Func<ITestRunner, IReadOnlyList<string>, TimeSpan, Task<MutantRunResult>> run)
    {
        ArgumentNullException.ThrowIfNull(testIds);
        await OffContext.Leave();
        if (runners.Count == 1)
        {
            return await run(runners[0], testIds, timeout);
        }

        var total = TimeSpan.Zero;
        foreach (IGrouping<int, string> group in ByRunner(mutantId, testIds))
        {
            MutantRunResult result = await run(runners[group.Key], [.. group.Select(WithoutIndex)], Durations.Max(timeout - total, TimeSpan.FromSeconds(1)));
            total += result.Duration;
            if (result.Status != MutantStatus.Survived)
            {
                return From(group.Key, result, total);
            }
        }

        return new MutantRunResult(MutantStatus.Survived, null, total);
    }

    /// <inheritdoc />
    /// <remarks>Of a project that reaches a mutant and knows no more, every test counts.</remarks>
    public async Task<IReadOnlyDictionary<int, IReadOnlySet<string>>> FindTestsInNewProcessAsync(IReadOnlyCollection<int> mutantIds, CancellationToken cancellationToken)
    {
        await OffContext.Leave();
        if (runners.Count == 1)
        {
            return await runners[0].FindTestsInNewProcessAsync(mutantIds, cancellationToken);
        }

        var known = new Dictionary<int, IReadOnlySet<string>>();
        var found = new List<(int Runner, HashSet<int> Reached, IReadOnlyDictionary<int, IReadOnlySet<string>> Tests)>();
        for (int i = 0; i < _coverage.Length; i++)
        {
            var reached = _coverage[i].Tests.SelectMany(t => t.CoveredMutantIds).ToHashSet();
            int[] own = [.. mutantIds.Where(reached.Contains)];
            found.Add((i, reached, own.Length == 0 ? new Dictionary<int, IReadOnlySet<string>>() : await runners[i].FindTestsInNewProcessAsync(own, cancellationToken)));
        }

        foreach (int id in mutantIds.Where(id => found.Exists(f => f.Tests.ContainsKey(id))).Distinct())
        {
            known[id] = found
                .Where(f => f.Reached.Contains(id))
                .SelectMany(f => (f.Tests.TryGetValue(id, out IReadOnlySet<string>? tests) ? tests : _coverage[f.Runner].Tests.Select(t => t.TestId)).Select(test => $"{f.Runner}{Separator}{test}"))
                .ToHashSet(StringComparer.Ordinal);
        }

        return known;
    }

    /// <inheritdoc />
    /// <remarks>Each project has a process of its own, so a mutant goes through the stages of one project after the other.</remarks>
    public async Task<StagedRunResult> RunMutantInStagesAsync(int mutantId, IReadOnlyList<TestStage> stages, int hitLimit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(stages);
        await OffContext.Leave();
        if (runners.Count == 1)
        {
            return await runners[0].RunMutantInStagesAsync(mutantId, stages, hitLimit, cancellationToken);
        }

        var total = TimeSpan.Zero;
        TimeSpan limit = TimeSpan.Zero;
        foreach (int runner in ByRunner(mutantId, stages.SelectMany(s => s.TestIds)).Select(g => g.Key))
        {
            (int Stage, TestStage Tests)[] own = [.. stages
                .Select((s, i) => (i, s with { TestIds = [.. s.TestIds.Where(id => Index(id) == runner).Select(WithoutIndex)] }))
                .Where(s => s.Item2.TestIds.Count > 0)];
            StagedRunResult run = await runners[runner].RunMutantInStagesAsync(mutantId, [.. own.Select(s => s.Tests)], hitLimit, cancellationToken);
            total += run.Result.Duration;
            limit = run.Limit;
            if (run.Result.Status != MutantStatus.Survived)
            {
                return new StagedRunResult(From(runner, run.Result, total), own[run.StagesRun - 1].Stage + 1, limit);
            }
        }

        return new StagedRunResult(new MutantRunResult(MutantStatus.Survived, null, total), stages.Count, limit);
    }

    /// <summary>The tests of each runner, without the runners that cannot reach the mutant (unless none can).</summary>
    private List<IGrouping<int, string>> ByRunner(int mutantId, IEnumerable<string> testIds)
    {
        List<IGrouping<int, string>> groups = [.. testIds.GroupBy(Index).OrderBy(g => g.Key)];
        return canReach is not null && groups.Where(g => canReach(mutantId, g.Key)).ToList() is { Count: > 0 } reachable ? reachable : groups;
    }

    private static MutantRunResult From(int runner, MutantRunResult result, TimeSpan total) => result with
    {
        KillingTestId = result.KillingTestId is null ? null : $"{runner}{Separator}{result.KillingTestId}",
        Duration = total,
    };

    /// <inheritdoc />
    public async Task<IReadOnlyCollection<int>> FindDoubtfulVerdictsAsync(CancellationToken cancellationToken)
    {
        var doubtful = new SortedSet<int>();
        foreach (ITestRunner runner in runners)
        {
            doubtful.UnionWith(await runner.FindDoubtfulVerdictsAsync(cancellationToken).ConfigureAwait(false));
        }

        return doubtful;
    }

    /// <inheritdoc />
    public IReadOnlyCollection<int> UncheckedVerdicts => [.. runners.SelectMany(r => r.UncheckedVerdicts).Distinct()];

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        foreach (ITestRunner runner in runners)
        {
            await runner.DisposeAsync().ConfigureAwait(false);
        }
    }

    private static string WithoutIndex(string id) => id[(id.IndexOf(Separator, StringComparison.Ordinal) + 1)..];

    private static int Index(string id) =>
        int.Parse(id.AsSpan(0, id.IndexOf(Separator, StringComparison.Ordinal)), System.Globalization.CultureInfo.InvariantCulture);
}
