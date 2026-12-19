namespace MutateNet.Core;

/// <summary>
/// Drives one test platform. Implemented in milestone 2 (warm Microsoft.Testing.Platform hosts in server mode);
/// the shape is fixed now so the scheduler and the language modules can be written against it.
/// </summary>
public interface ITestRunner : IAsyncDisposable
{
    /// <summary>Runs every test once with no mutant active and records which mutants each test reaches.</summary>
    Task<CoverageResult> RunCoveragePassAsync(CancellationToken cancellationToken);

    /// <summary>Runs the given tests with one mutant active and stops at the first failure.</summary>
    Task<MutantRunResult> RunMutantAsync(int mutantId, IReadOnlyList<string> testIds, TimeSpan timeout, CancellationToken cancellationToken);
}

/// <summary>Per-test results of the coverage pass.</summary>
/// <param name="Tests">Every test that ran.</param>
/// <param name="StaticMutantIds">
/// Mutants reached outside any test (while the host loaded or discovered tests). They are not attributed to
/// one test, so every test must run against them.
/// </param>
public sealed record CoverageResult(IReadOnlyList<TestCoverage> Tests, IReadOnlyList<int> StaticMutantIds);

/// <summary>One test's baseline result and the mutants it reached.</summary>
public sealed record TestCoverage(string TestId, string DisplayName, bool Passed, TimeSpan Duration, IReadOnlyList<int> CoveredMutantIds);

/// <summary>The outcome of running tests against one mutant.</summary>
public sealed record MutantRunResult(MutantStatus Status, string? KillingTestId, TimeSpan Duration);
