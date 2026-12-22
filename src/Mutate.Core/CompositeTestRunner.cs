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

    /// <inheritdoc />
    public async Task<CoverageResult> RunCoveragePassAsync(CancellationToken cancellationToken)
    {
        if (runners.Count == 1)
        {
            return await runners[0].RunCoveragePassAsync(cancellationToken).ConfigureAwait(false);
        }

        using var gate = new SemaphoreSlim(coverageConcurrency > 0 ? coverageConcurrency : runners.Count);
        CoverageResult[] results = await Task.WhenAll(runners.Select(async r =>
        {
            await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                return await r.RunCoveragePassAsync(cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                gate.Release();
            }
        })).ConfigureAwait(false);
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
            HostCpuUtilization = results.All(r => r.HostCpuUtilization is not null) ? results.Sum(r => r.HostCpuUtilization!.Value) : null,
        };
    }

    /// <inheritdoc />
    public Task<MutantRunResult> RunMutantAsync(int mutantId, IReadOnlyList<string> testIds, TimeSpan timeout, bool freshHost, CancellationToken cancellationToken) =>
        RunMutantAsync(mutantId, testIds, timeout, freshHost, hitLimit: 0, cancellationToken);

    /// <inheritdoc />
    public async Task<MutantRunResult> RunMutantAsync(int mutantId, IReadOnlyList<string> testIds, TimeSpan timeout, bool freshHost, int hitLimit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(testIds);
        if (runners.Count == 1)
        {
            return await runners[0].RunMutantAsync(mutantId, testIds, timeout, freshHost, hitLimit, cancellationToken).ConfigureAwait(false);
        }

        var total = TimeSpan.Zero;
        MutantRunResult? last = null;
        IEnumerable<IGrouping<int, string>> groups = testIds.GroupBy(Index).OrderBy(g => g.Key).ToList();
        if (canReach is not null && groups.Where(g => canReach(mutantId, g.Key)).ToList() is { Count: > 0 } reachable)
        {
            groups = reachable;
        }

        foreach (IGrouping<int, string> group in groups)
        {
            MutantRunResult result = await runners[group.Key]
                .RunMutantAsync(mutantId, [.. group.Select(id => id[(id.IndexOf(Separator, StringComparison.Ordinal) + 1)..])], Max(timeout - total, TimeSpan.FromSeconds(1)), freshHost, hitLimit, cancellationToken)
                .ConfigureAwait(false);
            total += result.Duration;
            last = result;
            if (result.Status != MutantStatus.Survived)
            {
                return result with
                {
                    KillingTestId = result.KillingTestId is null ? null : $"{group.Key}{Separator}{result.KillingTestId}",
                    Duration = total,
                };
            }
        }

        return (last ?? new MutantRunResult(MutantStatus.Survived, null, TimeSpan.Zero)) with { Duration = total };
    }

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
    public async ValueTask DisposeAsync()
    {
        foreach (ITestRunner runner in runners)
        {
            await runner.DisposeAsync().ConfigureAwait(false);
        }
    }

    private static TimeSpan Max(TimeSpan a, TimeSpan b) => a > b ? a : b;

    private static int Index(string id) =>
        int.Parse(id.AsSpan(0, id.IndexOf(Separator, StringComparison.Ordinal)), System.Globalization.CultureInfo.InvariantCulture);
}
