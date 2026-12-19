namespace MutateNet.Core;

/// <summary>The outcome of a single mutant.</summary>
public enum MutantStatus
{
    /// <summary>Generated and placed, but not tested yet.</summary>
    Pending = 0,

    /// <summary>At least one test failed while the mutant was active.</summary>
    Killed,

    /// <summary>Every covering test passed while the mutant was active.</summary>
    Survived,

    /// <summary>The covering tests did not finish within the time limit.</summary>
    Timeout,

    /// <summary>No test reaches the mutated code.</summary>
    NoCoverage,

    /// <summary>The mutant could not be compiled and was removed from the assembly.</summary>
    CompileError,

    /// <summary>The test host failed in a way that could not be attributed to a test.</summary>
    RuntimeError,

    /// <summary>Excluded by configuration or an inline suppression comment.</summary>
    Ignored,
}

/// <summary>Helpers over <see cref="MutantStatus"/>.</summary>
public static class MutantStatusExtensions
{
    /// <summary>True for outcomes that count as detected in the mutation score.</summary>
    public static bool IsDetected(this MutantStatus status) =>
        status is MutantStatus.Killed or MutantStatus.Timeout;

    /// <summary>True for outcomes that count in the mutation score denominator.</summary>
    public static bool IsValid(this MutantStatus status) =>
        status is MutantStatus.Killed or MutantStatus.Survived or MutantStatus.Timeout or MutantStatus.NoCoverage;
}
