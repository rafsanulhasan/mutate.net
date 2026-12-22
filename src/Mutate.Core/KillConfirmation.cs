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
    /// Runs <paramref name="testIds"/> on the original code <paramref name="runs"/> times and returns the ones that
    /// failed at least once. A run stops at its first failure, so each failing test is taken out and the rest run
    /// again. A run that times out or crashes stops the check, since it cannot say which test was at fault.
    /// </summary>
    public static async Task<IReadOnlySet<string>> FindFailingAsync(
        ITestRunner runner, IReadOnlyCollection<string> testIds, Func<IReadOnlyCollection<string>, TimeSpan> timeLimit, int runs, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(testIds);
        ArgumentNullException.ThrowIfNull(timeLimit);
        var failing = new HashSet<string>(StringComparer.Ordinal);
        for (int run = 0; run < runs; run++)
        {
            var remaining = new List<string>(testIds.Where(t => !failing.Contains(t)).Order(StringComparer.Ordinal));
            while (remaining.Count > 0)
            {
                MutantRunResult result = await runner.RunMutantAsync(NoMutant, [.. remaining], timeLimit(remaining), freshHost: true, hitLimit: 0, cancellationToken).ConfigureAwait(false);
                if (result.Status != MutantStatus.Killed || result.KillingTestId is not { } failed || !remaining.Remove(failed))
                {
                    break;
                }

                failing.Add(failed);
            }
        }

        return failing;
    }
}
