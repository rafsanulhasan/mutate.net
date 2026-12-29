namespace MutateNet.Mtp.Dependencies;

/// <summary>A test as its framework names it.</summary>
/// <param name="Class">The full name of its class, or null when the framework reports none.</param>
/// <param name="Method">The name of its method, or null.</param>
public readonly record struct TestName(string? Class, string? Method);

/// <summary>What the tests of an application depend on, as fingerprints that change when it does.</summary>
public interface ITestDependencies
{
    /// <summary>The fingerprint of an application of which every part counts, for tests that read it as a whole (architecture tests).</summary>
    string Whole { get; }

    /// <summary>
    /// The fingerprint of each test, in order; null for one that depends on something that cannot be told.
    /// </summary>
    /// <param name="tests">The tests that ran.</param>
    /// <param name="application">All tests of the application, run or not.</param>
    /// <param name="files">The source files with mutants that each test reached, as full paths.</param>
    /// <param name="staticFiles">Those with mutants that were reached outside any test.</param>
    IReadOnlyList<string?> Fingerprints(IReadOnlyList<TestName> tests, IReadOnlyCollection<TestName> application, Func<int, IEnumerable<string>> files, IReadOnlyCollection<string> staticFiles);
}
