namespace MutateNet.Core;

/// <summary>
/// One more look at a survivor in code where threads meet (<see cref="Mutant.UsesThreads"/>). Some changes there only matter when a second
/// thread comes at the wrong moment, and then it is luck whether a test finds them. So its tests run once more, and every thread pauses
/// where the mutant is.
/// </summary>
/// <param name="runner">What runs the tests.</param>
internal sealed class PausedLook(ITestRunner runner)
{
    /// <summary>
    /// How often the tests have to pass with the same pauses and no mutant before a kill counts. A test that depends on time fails there
    /// now and then.
    /// </summary>
    internal const int Checks = 3;

    /// <summary>Why a mutant is killed that survived at first. Only this tells such a kill from the others, also in the saved verdicts.</summary>
    public const string Reason = "Found when threads pause at the mutant: it only matters when two of them meet there.";

    /// <summary>Whether the mutant was found this way.</summary>
    public static bool Found(Mutant mutant) => mutant is { Status: MutantStatus.Killed, StatusReason: Reason };

    // Their mutants run helpers that settle the order of threads, or the time, by themselves. Pauses add nothing, and since a helper takes longer than
    // the original code, a test that is only just in time would fail with the mutant every time and never without it.
    private static readonly string[] s_settled = ["async.", "parallel.", "property.parallel.", "property.performance."];

    /// <summary>Whether the mutant still needs this look.</summary>
    public bool Needs(Mutant mutant) =>
        mutant is { Status: MutantStatus.Survived, UsesThreads: true } && runner.CanPause && !Array.Exists(s_settled, s => mutant.MutatorId.StartsWith(s, StringComparison.Ordinal));

    /// <summary>
    /// The kill, or that it survived. Anything else says nothing about the mutant: its tests passed without the pauses, so a stop or a
    /// process that ended is the pauses' doing. <see cref="MutantRunResult.Duration"/> is the time of all runs.
    /// </summary>
    public async Task<MutantRunResult> LookAsync(int mutantId, IReadOnlyList<string> testIds, TimeSpan timeout, int hitLimit, CancellationToken cancellationToken)
    {
        MutantRunResult result = await runner.RunWithPausesAsync(mutantId, testIds, timeout, hitLimit, original: false, cancellationToken);
        TimeSpan total = result.Duration;
        bool killed = result.Status == MutantStatus.Killed;
        if (killed)
        {
            // A test that fails now and then, whatever the code does, seldom does so twice. One that finds the mutant does.
            MutantRunResult again = await runner.RunWithPausesAsync(mutantId, testIds, timeout, hitLimit, original: false, cancellationToken);
            total += again.Duration;
            killed = again.Status == MutantStatus.Killed;
        }

        for (int i = 0; i < Checks && killed; i++)
        {
            MutantRunResult without = await runner.RunWithPausesAsync(mutantId, testIds, timeout, hitLimit: 0, original: true, cancellationToken);
            total += without.Duration;
            killed = without.Status == MutantStatus.Survived;
        }

        return killed ? result with { Duration = total, Reason = Reason } : new MutantRunResult(MutantStatus.Survived, null, total);
    }
}
