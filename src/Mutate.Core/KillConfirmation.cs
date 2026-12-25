namespace MutateNet.Core;

/// <summary>
/// Kill confirmation (<c>--confirm-kills</c>): after the mutant phase, the tests that killed mutants run again on the
/// original code, with no mutant active, in a fresh process. A test that fails there is flaky (or depends on state
/// another test leaves), so its kills prove nothing: each mutant it killed is tested again without it. From Walker's
/// <c>--confirm-kills</c>.
/// </summary>
public static class KillConfirmation
{
    /// <summary>The mutant id that activates no mutant: every runtime switch compares against a mutant id of 1 or more.</summary>
    public const int NoMutant = 0;

    /// <summary>
    /// How often one check may split a run that did not finish. Finding one hanging test among a thousand takes ten
    /// splits; past this many the tests still in doubt are left unfinished, so that a check whose every run hangs ends.
    /// </summary>
    internal const int MaxSplits = 30;

    /// <summary>
    /// Runs <paramref name="testIds"/> on the original code <paramref name="runs"/> times. A run stops at its first
    /// failure, so each failing test is taken out and the rest run again. A run that times out or crashes says nothing
    /// about its tests, so its two halves run on their own until the test at fault stands alone.
    /// </summary>
    public static async Task<KillCheck> CheckAsync(
        ITestRunner runner, IReadOnlyCollection<string> testIds, Func<IReadOnlyCollection<string>, TimeSpan> timeLimit, int runs, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(testIds);
        ArgumentNullException.ThrowIfNull(timeLimit);
        await OffContext.Leave();
        var failing = new HashSet<string>(StringComparer.Ordinal);
        var unfinished = new HashSet<string>(StringComparer.Ordinal);
        int splits = 0;
        for (int run = 0; run < runs; run++)
        {
            var groups = new Stack<List<string>>();
            groups.Push([.. testIds.Where(t => !failing.Contains(t) && !unfinished.Contains(t)).Order(StringComparer.Ordinal)]);
            while (groups.TryPop(out List<string>? group))
            {
                if (group.Count == 0)
                {
                    continue;
                }

                MutantRunResult result = await runner.RunMutantAsync(NoMutant, [.. group], timeLimit(group), freshHost: true, hitLimit: 0, cancellationToken);
                if (result.Status == MutantStatus.Survived)
                {
                    continue;
                }

                if (result.Status == MutantStatus.Killed && result.KillingTestId is { } failed && group.Remove(failed))
                {
                    failing.Add(failed);
                    groups.Push(group);
                }
                else if (group.Count == 1 || splits == MaxSplits)
                {
                    unfinished.UnionWith(group);
                }
                else
                {
                    splits++;
                    int half = group.Count / 2;
                    groups.Push(group[half..]);
                    groups.Push(group[..half]);
                }
            }
        }

        return new KillCheck(failing, unfinished);
    }
}

/// <summary>What <see cref="KillConfirmation.CheckAsync"/> found; every other test passed in every run.</summary>
/// <param name="Failing">The tests that failed on the original code at least once.</param>
/// <param name="Unfinished">The tests that could not be checked, since a run of them timed out or crashed.</param>
public sealed record KillCheck(IReadOnlySet<string> Failing, IReadOnlySet<string> Unfinished);
