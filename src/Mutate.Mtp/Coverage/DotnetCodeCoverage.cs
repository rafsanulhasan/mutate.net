using MutateNet.Core;

namespace MutateNet.Mtp;

/// <summary>A test application, and the projects whose coverage it is run for.</summary>
public sealed record DotnetCoverageRequest
{
    /// <summary>How to run the tests: the same settings the mutants are tested with, without a mutated assembly.</summary>
    public required MtpTestRunnerOptions Tests { get; init; }

    /// <summary>The projects, each with the file name of its assembly in the test output.</summary>
    public required IReadOnlyList<(string ProjectPath, string AssemblyName)> Projects { get; init; }
}

/// <summary>
/// Measures the line, branch and method coverage of C# and F# projects: one run of the tests over the original code, with
/// probes in it (see <see cref="CoverageInstrumenter"/>), in a sandbox and a test host of its own. The mutated assembly can't
/// tell, since it has other lines and branches than the source.
/// </summary>
public static class DotnetCodeCoverage
{
    /// <summary>
    /// Runs the tests and returns the coverage of each project, by its path. Never fails on account of the tests or the
    /// assemblies: the coverage then holds only a note that says why there are no figures.
    /// </summary>
    public static async Task<IReadOnlyDictionary<string, CodeCoverage>> MeasureAsync(DotnetCoverageRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        await OffContext.Leave();
        MtpTestRunnerOptions tests = request.Tests;
        var result = request.Projects.ToDictionary(p => p.ProjectPath, _ => new CodeCoverage(), StringComparer.OrdinalIgnoreCase);
        if (WasmTestApplication.Is(tests.TestApplicationPath))
        {
            return Unmeasured("Coverage is not measured for tests that run in WebAssembly.");
        }

        // Another build of the assembly must not end up in the same folder, so each request has its own.
        string probed = Path.Combine(tests.WorkingDirectory, "coverage");
        string output = Path.GetDirectoryName(Path.GetFullPath(tests.TestApplicationPath))!;
        try
        {
            var instrumenter = new CoverageInstrumenter();
            var assemblies = new List<string>();
            foreach ((string project, string assembly) in request.Projects)
            {
                string original = Path.Combine(output, assembly);
                string? problem = File.Exists(original) ? instrumenter.Instrument(original, project, probed) : $"{assembly} is not in the output of {Path.GetFileNameWithoutExtension(tests.TestApplicationPath)}.";
                if (problem is null)
                {
                    assemblies.Add(Path.Combine(probed, assembly));
                }
                else
                {
                    result[project].AddNote(problem);
                }
            }

            if (assemblies.Count == 0)
            {
                return result;
            }

            int[]? counts;
            var runner = new MtpTestRunner(tests.ForCoverage(assemblies, instrumenter.Count, Path.Combine(tests.WorkingDirectory, "run")));
            await using (runner)
            {
                counts = await runner.CountAsync(cancellationToken);
            }

            // Without a test, nothing is covered: that is a figure too.
            foreach ((string project, CodeCoverage coverage) in instrumenter.Read(counts ?? new int[instrumenter.Count + 1]))
            {
                result[project].Merge(coverage);
            }

            return result;
        }
        catch (Exception ex) when (ex is HostFailedException or HostTimeoutException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return Unmeasured($"The coverage run of {Path.GetFileNameWithoutExtension(tests.TestApplicationPath)} failed: {ex.Message.Split('\n')[0].Trim()}");
        }
        finally
        {
            if (!tests.KeepWorkingDirectory)
            {
                TestSandbox.TryDeleteDirectory(tests.WorkingDirectory);
            }
        }

        Dictionary<string, CodeCoverage> Unmeasured(string note)
        {
            foreach (CodeCoverage coverage in result.Values)
            {
                coverage.AddNote(note);
            }

            return result;
        }
    }

    /// <summary>The settings for the one host that runs the assemblies with probes.</summary>
    private static MtpTestRunnerOptions ForCoverage(this MtpTestRunnerOptions tests, IReadOnlyList<string> assemblies, int probes, string directory) => new()
    {
        TestApplicationPath = tests.TestApplicationPath,
        MutatedAssemblyPaths = assemblies,
        MutantCount = probes,
        WorkingDirectory = directory,
        Concurrency = 1,
        CoverageTimeout = tests.CoverageTimeout,
        FirstRunTimeout = tests.FirstRunTimeout,
        KeepWorkingDirectory = tests.KeepWorkingDirectory,
        TestFilter = tests.TestFilter,
        RunSettings = tests.RunSettings,
        LeaveOut = tests.LeaveOut,
        PropertySeed = tests.PropertySeed,
        PlaywrightTimeout = tests.PlaywrightTimeout,
    };
}
