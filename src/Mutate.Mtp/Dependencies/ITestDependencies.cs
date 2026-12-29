namespace MutateNet.Mtp.Dependencies;

/// <summary>What the tests of an application depend on, as fingerprints that change when it does.</summary>
public interface ITestDependencies
{
    /// <summary>The fingerprint of an application of which every part counts, for tests that read it as a whole (architecture tests).</summary>
    string Whole { get; }

    /// <summary>
    /// The fingerprint of each test, in order; null for one that depends on something that cannot be told.
    /// </summary>
    /// <param name="tests">The tests that ran, by the class that the framework reports.</param>
    /// <param name="testClasses">The classes of all tests of the application, run or not.</param>
    /// <param name="files">The source files with mutants that each test reached, as full paths.</param>
    /// <param name="staticFiles">Those with mutants that were reached outside any test.</param>
    IReadOnlyList<string?> Fingerprints(IReadOnlyList<string?> tests, IReadOnlySet<string> testClasses, Func<int, IEnumerable<string>> files, IReadOnlyCollection<string> staticFiles);
}
