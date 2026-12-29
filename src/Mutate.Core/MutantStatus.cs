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

    /// <summary>The covering tests did not finish within the time limit, and a second look with higher limits confirmed it. Counts as killed.</summary>
    Timeout,

    /// <summary>The mutated code ran far more often than without the mutant (an endless loop), so the run was stopped, and a second look with higher limits confirmed it. Counts as killed.</summary>
    HitLimit,

    /// <summary>No test reaches the mutated code.</summary>
    NoCoverage,

    /// <summary>The mutant could not be compiled and was removed from the assembly.</summary>
    CompileError,

    /// <summary>The test host failed in a way that could not be attributed to a test.</summary>
    RuntimeError,

    /// <summary>Excluded by configuration or an inline suppression comment.</summary>
    Ignored,

    /// <summary>A limit stopped the mutant, and the second look gave no clear answer: it says nothing about the tests and is not counted.</summary>
    Unconfirmed,
}
