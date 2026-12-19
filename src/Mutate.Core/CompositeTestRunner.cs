namespace MutateNet.Core;

/// <summary>
/// Presents several test runners (one per test project) as one. Test ids are prefixed with the runner's index
/// so they stay unique; a mutant runs each project's covering tests in turn and stops at the first kill.
/// </summary>
public sealed class CompositeTestRunner(IReadOnlyList<ITestRunner> runners) : ITestRunner
{
    private const char Separator = '|';

    /// <inheritdoc />
    public async Task<CoverageResult> RunCoveragePassAsync(CancellationToken cancellationToken)
    {
        if (runners.Count == 1)
        {
            return await runners[0].RunCoveragePassAsync(cancellationToken).ConfigureAwait(false);
        }

        CoverageResult[] results = await Task.WhenAll(runners.Select(r => r.RunCoveragePassAsync(cancellationToken))).ConfigureAwait(false);
        var tests = new List<TestCoverage>();
        var staticIds = new SortedSet<int>();
        for (int i = 0; i < results.Length; i++)
        {
            tests.AddRange(results[i].Tests.Select(t => t with { TestId = $"{i}{Separator}{t.TestId}" }));
            staticIds.UnionWith(results[i].StaticMutantIds);
        }

        return new CoverageResult(tests, [.. staticIds]);
    }

    /// <inheritdoc />
    public async Task<MutantRunResult> RunMutantAsync(int mutantId, IReadOnlyList<string> testIds, TimeSpan timeout, bool freshHost, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(testIds);
        if (runners.Count == 1)
        {
            return await runners[0].RunMutantAsync(mutantId, testIds, timeout, freshHost, cancellationToken).ConfigureAwait(false);
        }

        var total = TimeSpan.Zero;
        MutantRunResult? last = null;
        foreach (IGrouping<int, string> group in testIds.GroupBy(Index).OrderBy(g => g.Key))
        {
            MutantRunResult result = await runners[group.Key]
                .RunMutantAsync(mutantId, [.. group.Select(id => id[(id.IndexOf(Separator, StringComparison.Ordinal) + 1)..])], Max(timeout - total, TimeSpan.FromSeconds(1)), freshHost, cancellationToken)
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
