namespace MutateNet.Core;

/// <summary>
/// Drives one test platform. Implemented in milestone 2 (warm Microsoft.Testing.Platform hosts in server mode);
/// the shape is fixed now so the scheduler and the language modules can be written against it.
/// </summary>
public interface ITestRunner : IAsyncDisposable
{
    /// <summary>Runs every test once with no mutant active and records which mutants each test reaches.</summary>
    Task<CoverageResult> RunCoveragePassAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Runs the given tests with one mutant active and stops at the first failure. With
    /// <paramref name="freshHost"/>, the mutant is active from the moment a new test process starts, so code that
    /// runs once per process (static constructors and initializers) sees it.
    /// </summary>
    Task<MutantRunResult> RunMutantAsync(int mutantId, IReadOnlyList<string> testIds, TimeSpan timeout, bool freshHost, CancellationToken cancellationToken);

    /// <summary>Runs the given tests with one mutant active in a warm host and stops at the first failure.</summary>
    Task<MutantRunResult> RunMutantAsync(int mutantId, IReadOnlyList<string> testIds, TimeSpan timeout, CancellationToken cancellationToken) =>
        RunMutantAsync(mutantId, testIds, timeout, freshHost: false, cancellationToken);
}

/// <summary>Per-test results of the coverage pass.</summary>
/// <param name="Tests">Every test that ran.</param>
/// <param name="StaticMutantIds">
/// Mutants reached outside any test (while the host loaded or discovered tests). They are not attributed to
/// one test, so every test must run against them.
/// </param>
public sealed record CoverageResult(IReadOnlyList<TestCoverage> Tests, IReadOnlyList<int> StaticMutantIds);

/// <summary>One test's baseline result and the mutants it reached.</summary>
/// <param name="TestId">The id to run the test by in this run.</param>
/// <param name="DisplayName">The test's full name, stable across runs.</param>
/// <param name="Passed">Whether the test passed with no mutant active.</param>
/// <param name="Duration">The baseline duration.</param>
/// <param name="CoveredMutantIds">The mutants the test reached.</param>
/// <param name="Fingerprint">A hash of the test's source, when known; a cached result is reused only if it is unchanged.</param>
/// <param name="SourceFile">The file that declares the test, when the framework reports it.</param>
public sealed record TestCoverage(string TestId, string DisplayName, bool Passed, TimeSpan Duration, IReadOnlyList<int> CoveredMutantIds, string? Fingerprint = null, string? SourceFile = null);

/// <summary>The outcome of running tests against one mutant.</summary>
public sealed record MutantRunResult(MutantStatus Status, string? KillingTestId, TimeSpan Duration);
