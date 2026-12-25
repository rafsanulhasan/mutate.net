using System.Globalization;
using MutateNet.Core;
using MutateNet.CSharp;
using MutateNet.CSharp.Architecture;
using MutateNet.Mtp;

namespace MutateNet.Cli;

/// <summary>
/// Which tests of a run are architecture tests: those that use NetArchTest or ArchUnitNET, and those
/// <c>--architecture-tests</c> names. They run apart from the others (<see cref="ArchitectureTestRunner"/>).
/// </summary>
internal sealed class ArchitectureTestSelection
{
    private readonly Dictionary<string, ArchitectureTests> _found;
    private readonly TestFilter? _named;

    private ArchitectureTestSelection(Dictionary<string, ArchitectureTests> found, TestFilter? named)
    {
        _found = found;
        _named = named;
    }

    /// <summary>The test applications that have, or with a filter may have, architecture tests.</summary>
    public IReadOnlyList<string> Applications => [.. _found.Where(f => _named is not null || !f.Value.IsEmpty).Select(f => f.Key)];

    public static ArchitectureTestSelection Find(IReadOnlyList<string> testApplications, TestFilter? named) =>
        new(testApplications.Distinct(StringComparer.Ordinal).ToDictionary(a => a, ArchitectureTests.Find, StringComparer.Ordinal), named);

    /// <summary>The test that tells an application's architecture tests from the others; null when it has none.</summary>
    public Func<DiscoveredTest, bool>? For(string testApplication)
    {
        ArchitectureTests found = _found.GetValueOrDefault(testApplication, ArchitectureTests.None);
        return found.IsEmpty && _named is null
            ? null
            : test => found.Contains(test.FullyQualifiedName) || _named?.Matches(test.ToTestInfo()) == true;
    }

    /// <summary>The runner for an application's architecture tests; null when it has none, or no architecture mutant was made.</summary>
    public ITestRunner? RunnerFor(string testApplication, IReadOnlyList<MutationBuildResult> results, string workingDirectory, SchedulerOptions options, bool keepWork, TestFilter? testFilter, TestFingerprints fingerprints, RunSettings? runSettings, CliHost host)
    {
        IAssemblyVariants[] variants = [.. results.Select(r => r.Variants).OfType<IAssemblyVariants>()];
        return variants.Length == 0 || For(testApplication) is not { } isArchitectureTest
            ? null
            : host.ArchitectureRunner(new ArchitectureTestRunnerOptions
            {
                TestApplicationPath = testApplication,
                Variants = variants,
                IsArchitectureTest = isArchitectureTest,
                WorkingDirectory = workingDirectory,
                Concurrency = options.Concurrency,
                Fingerprint = test => fingerprints.Compute(test.FilePath, test.LineStart),
                TestFilter = testFilter,
                RunSettings = runSettings,
                KeepWorkingDirectory = keepWork,
                Timings = options.Timings,
            });
    }

    /// <summary>What the run says about them, or null when there are none.</summary>
    public static string? Line(ArchitectureTestSelection selection, IEnumerable<Mutant> mutants)
    {
        IReadOnlyList<string> applications = selection.Applications;
        if (applications.Count == 0)
        {
            return null;
        }

        int count = mutants.Count(m => m.Origin == "architecture");
        string names = string.Join(", ", applications.Select(Path.GetFileNameWithoutExtension));
        return count == 0
            ? $"Architecture tests in {names}: left out, since there are no arch.* mutants for them"
            : string.Create(CultureInfo.InvariantCulture, $"Architecture tests in {names}: run on their own against {count} arch.* mutants");
    }
}
