using MutateNet.Core;
using MutateNet.Mtp;

namespace MutateNet.Cli;

/// <summary>
/// Measures the line, branch and method coverage of a run's projects next to the rest of the run: it starts while the mutants
/// are placed, for C# and F# once the tests are built, so that it costs little time. Disposing it stops what still runs.
/// </summary>
internal sealed class CodeCoverageRun : IAsyncDisposable
{
    /// <summary>The folder for its sandboxes, under the output folder.</summary>
    public const string FolderName = "code-coverage";

    private static readonly TimeSpan s_patience = TimeSpan.FromSeconds(1);
    private readonly CancellationTokenSource _stop;
    private readonly Task<Dictionary<string, CodeCoverage>> _measuring;
    private readonly string _folder;

    private CodeCoverageRun(CancellationTokenSource stop, Task<Dictionary<string, CodeCoverage>> measuring, string folder)
    {
        _stop = stop;
        _measuring = measuring;
        _folder = folder;
    }

    /// <summary>What a run needs to know for it.</summary>
    /// <param name="Options">The run's options.</param>
    /// <param name="Architecture">The architecture tests, which run no code of the projects.</param>
    /// <param name="KeepWork">Leaves the sandboxes.</param>
    public sealed record Settings(CliApp.RunOptions Options, ArchitectureTestSelection Architecture, bool KeepWork);

    /// <summary>Starts to run each test application over the projects it is there for; null when that is turned off or there are none.</summary>
    public static CodeCoverageRun? Start(IEnumerable<(string Application, IReadOnlyList<string> Projects)> tests, Settings settings, CliHost host, CancellationToken cancellationToken)
    {
        (string Application, IReadOnlyList<string> Projects)[] all = [.. tests.Where(t => t.Projects.Count > 0)];
        if (!settings.Options.CodeCoverage || all.Length == 0)
        {
            return null;
        }

        string folder = Path.Combine(settings.Options.OutputDirectory, FolderName);
        TestSandbox.TryDeleteDirectory(folder);
        var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        return new CodeCoverageRun(stop, MeasureAsync(all, folder, settings, host, stop.Token), folder);
    }

    /// <summary>Starts to measure a project in a language besides C# and F#.</summary>
    public static CodeCoverageRun Start(LanguageCoverageRequest request, CliApp.RunOptions options, bool keepWork, CliHost host, CancellationToken cancellationToken)
    {
        string folder = Path.Combine(request.OutputDirectory, FolderName);
        TestSandbox.TryDeleteDirectory(folder);
        var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        return new CodeCoverageRun(stop, MeasureAsync(), folder);

        async Task<Dictionary<string, CodeCoverage>> MeasureAsync()
        {
            using (options.Scheduler.Timings?.Measure("code coverage"))
            {
                CodeCoverage coverage = await host.LanguageCoverage(request, stop.Token);
                if (!keepWork)
                {
                    TestSandbox.TryDeleteDirectory(folder);
                }

                return new Dictionary<string, CodeCoverage>(StringComparer.OrdinalIgnoreCase) { [request.Project] = coverage };
            }
        }
    }

    /// <summary>Waits until the coverage is measured. A failure is left for <see cref="ResultAsync"/>.</summary>
    public async Task WaitAsync(CancellationToken cancellationToken)
    {
        await ((Task)_measuring).WaitAsync(cancellationToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        cancellationToken.ThrowIfCancellationRequested();
    }

    /// <summary>
    /// The coverage of each project, by its path. When its tests take longer than all the mutants did, waiting for them is a step
    /// that <paramref name="steps"/> shows.
    /// </summary>
    public async Task<Dictionary<string, CodeCoverage>> ResultAsync(StepReporter steps, string label, CancellationToken cancellationToken)
    {
        await ((Task)_measuring).WaitAsync(s_patience, cancellationToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        return _measuring.IsCompleted
            ? await _measuring
            : await steps.StepAsync($"{label}: measuring code coverage", () => _measuring, cancellationToken);
    }

    private static async Task<Dictionary<string, CodeCoverage>> MeasureAsync((string Application, IReadOnlyList<string> Projects)[] tests, string folder, Settings settings, CliHost host, CancellationToken cancellationToken)
    {
        CliApp.RunOptions options = settings.Options;
        var results = new IReadOnlyDictionary<string, CodeCoverage>[tests.Length];
        using (options.Scheduler.Timings?.Measure("code coverage"))
        {
            await Parallel.ForAsync(
                0,
                tests.Length,
                new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, options.Scheduler.Concurrency / 2), CancellationToken = cancellationToken },
                async (i, token) =>
                {
                    (string application, IReadOnlyList<string> projects) = tests[i];
                    results[i] = await host.CodeCoverage(
                        new DotnetCoverageRequest
                        {
                            Projects = [.. projects.Select(p => (p, FrameworkRun.AssemblyName(p) + ".dll"))],
                            Tests = new MtpTestRunnerOptions
                            {
                                TestApplicationPath = application,
                                MutantCount = 0,
                                WorkingDirectory = Path.Combine(folder, i.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                                KeepWorkingDirectory = settings.KeepWork,
                                TestFilter = options.RunSettings.Filter(options.TestFilter, application),
                                RunSettings = options.RunSettings.For(application),
                                PropertySeed = options.PropertySeed,
                                PlaywrightTimeout = options.PlaywrightTimeout,
                                LeaveOut = settings.Architecture.For(application),
                                Memory = options.Memory,
                            },
                        },
                        token);
                });
        }

        var merged = new Dictionary<string, CodeCoverage>(StringComparer.OrdinalIgnoreCase);
        foreach ((string project, CodeCoverage coverage) in results.SelectMany(r => r))
        {
            if (merged.TryGetValue(project, out CodeCoverage? known))
            {
                known.Merge(coverage);
            }
            else
            {
                merged[project] = coverage;
            }
        }

        return merged;
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        using (_stop)
        {
            await _stop.CancelAsync();
            await ((Task)_measuring).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }

        if (Directory.Exists(_folder) && !Directory.EnumerateFileSystemEntries(_folder).Any())
        {
            Directory.Delete(_folder);
        }
    }
}
