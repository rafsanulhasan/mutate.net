using System.Diagnostics;
using System.Globalization;
using System.Text;
using MutateNet.Core;
using MutateNet.CSharp;
using MutateNet.CSharp.Il;
using MutateNet.Mtp;

namespace MutateNet.Cli;

/// <summary>
/// A run over every C# project of a solution. The solution is built once; each project that is not a test project
/// is loaded (through one shared MSBuild workspace) and mutated with its own range of mutant ids; then every test
/// project runs once, from a sandbox that holds the mutated assembly of each project it references, in one pool of
/// warm hosts under one concurrency budget, so a test project that covers several projects starts, discovers its
/// tests and runs its coverage pass once. One report covers every project.
/// </summary>
internal static class SolutionRun
{
    /// <summary>Everything the run takes from the command line and the config.</summary>
    internal sealed record Context(
        CommandLine CommandLine,
        MutateConfig Config,
        string ConfigFiles,
        string BaseDirectory,
        string Solution,
        CliApp.RunOptions Options,
        StepReporter Steps,
        TextWriter Output,
        TextWriter Error,
        DateTimeOffset StartedAt,
        long Start,
        IlMutationMode IlMutation = IlMutationMode.Off)
    {
        /// <summary>The run's record, for the end-of-run summary and exit code.</summary>
        public required RunRecord Run { get; init; }

        /// <summary>What the run reaches outside the tool.</summary>
        public required CliHost Host { get; init; }
    }

    /// <summary>A project to mutate and what the run learned about it.</summary>
    private sealed class Target(string path, string folder)
    {
        public string Path { get; } = path;

        public string Name { get; } = System.IO.Path.GetFileNameWithoutExtension(path);

        /// <summary>Its own folder under the output directory, for the mutated assembly.</summary>
        public string Folder { get; } = folder;

        public List<string> TestProjects { get; } = [];

        public List<string> Errors { get; } = [];

        public MutationBuildResult? Result { get; set; }

        /// <summary>Its tests run threads of their own or measure time.</summary>
        public bool ThreadedTests { get; set; }

        /// <summary>Some of its tests drive a browser with Playwright.</summary>
        public bool BrowserTests { get; set; }

        public bool Mutated => Result is { ArtifactPath: not null, Errors.Count: 0 };
    }

    public static async Task<int> RunAsync(Context context, CancellationToken cancellationToken)
    {
        CommandLine commandLine = context.CommandLine;
        MutateConfig config = context.Config;
        CliApp.RunOptions options = context.Options;
        CliHost host = context.Host;
        StepReporter steps = context.Steps;
        TextWriter error = context.Error;
        string solution = context.Solution;
        string solutionDirectory = Path.GetDirectoryName(solution)!;
        string label = $"mutate.net {CliApp.Version}";

        IReadOnlyList<string> listed;
        try
        {
            listed = SolutionFile.ReadProjects(solution);
        }
        catch (Exception ex) when (ex is System.Xml.XmlException or IOException or UnauthorizedAccessException)
        {
            error.WriteLine($"{Path.GetFileName(solution)}: {ex.Message}");
            return CliApp.UsageError;
        }

        // Split the solution into projects to mutate and test projects.
        var csharp = new List<string>();
        foreach (string project in listed)
        {
            if (!File.Exists(project))
            {
                steps.Line($"{Path.GetFileName(solution)} lists {Path.GetRelativePath(solutionDirectory, project)}, which does not exist; skipped.");
            }
            else if (!project.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
            {
                steps.Detail($"skipped {Path.GetFileName(project)}: only C# projects are mutated");
            }
            else
            {
                csharp.Add(project);
            }
        }

        string[] testProjects = [.. csharp.Where(TestProjects.LooksLikeTestProject)];
        IEnumerable<string> patterns = commandLine.Values("--project-filter").Count > 0 ? commandLine.Values("--project-filter") : config.ProjectFilter;
        Func<string, bool> selected = ProjectFilter(
            [.. patterns.SelectMany(p => p.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))],
            solutionDirectory);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var targets = new List<Target>();
        foreach (string project in csharp.Except(testProjects, StringComparer.OrdinalIgnoreCase))
        {
            if (!selected(project))
            {
                steps.Detail($"skipped {Path.GetFileName(project)}: left out by the project filter");
                continue;
            }

            string name = Path.GetFileNameWithoutExtension(project);
            string folder = name;
            for (int n = 2; !names.Add(folder); n++)
            {
                folder = string.Create(CultureInfo.InvariantCulture, $"{name}-{n}");
            }

            targets.Add(new Target(project, Path.Combine(options.OutputDirectory, "projects", folder)));
        }

        // Each project's test projects: those that reference it, directly or through another project.
        bool runTests = !commandLine.Has("--no-test");
        IReadOnlyList<string> candidates = commandLine.Values("--test-project").Count > 0
            ? [.. commandLine.Values("--test-project").Select(host.FullPath)]
            : config.TestProjects.Count > 0
                ? [.. config.TestProjects.Select(t => Path.GetFullPath(Path.Combine(context.BaseDirectory, t)))]
                : testProjects;
        Dictionary<string, IReadOnlySet<string>> closures = candidates.ToDictionary(t => t, TestProjects.ReferenceClosure, StringComparer.OrdinalIgnoreCase);
        foreach (Target target in targets)
        {
            target.TestProjects.AddRange(candidates.Where(t => closures[t].Contains(target.Path)));
        }

        steps.Detail($"config: {context.ConfigFiles}");
        steps.Detail($"solution: {solution}");
        if (runTests)
        {
            foreach (Target untested in targets.Where(t => t.TestProjects.Count == 0))
            {
                steps.Line($"{untested.Name}: no test project references it; skipped.");
            }

            targets.RemoveAll(t => t.TestProjects.Count == 0);
        }

        if (targets.Count == 0)
        {
            error.WriteLine(runTests
                ? $"No project in {Path.GetFileName(solution)} has a test project that references it. Check --project-filter, or pass --no-test to only build mutants."
                : $"No project in {Path.GetFileName(solution)} to mutate. Check --project-filter.");
            return CliApp.UsageError;
        }

        string[] usedTests = [.. candidates.Where(t => targets.Any(p => p.TestProjects.Contains(t, StringComparer.OrdinalIgnoreCase)))];
        foreach (Target target in targets)
        {
            steps.Detail($"project: {target.Path}{(runTests ? $" (tests: {string.Join(", ", target.TestProjects.Select(Path.GetFileNameWithoutExtension))})" : "")}");
        }

        steps.Line($"{label}: {Path.GetFileName(solution)}: mutating {targets.Count} project(s){(runTests ? $" with {usedTests.Length} test project(s)" : "")}");

        // 1. Build: the whole solution once, then read each test project's output path. Should the solution not
        // build, the test projects build one by one, so a broken project only costs the projects that need it.
        var testApplications = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var testFailures = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (runTests)
        {
            using (context.Options.Scheduler.Timings?.Measure("build tests"))
            {
                options.RunSettings.Prepare(usedTests, options.Properties, host, cancellationToken);
                await BuildTestsAsync(context, usedTests, testApplications, testFailures, cancellationToken).ConfigureAwait(false);
            }
        }

        // 2. Load and mutate each project, one after another through one workspace, with ids that do not overlap.
        using var session = new MutateNet.CSharp.Loading.ProjectLoadSession();
        ILanguageModule module = host.CSharp(new DotnetModuleOptions(options.Properties, UseInputsCache: !commandLine.Has("--no-cache"), context.IlMutation, session));
        var architecture = ArchitectureTestSelection.Find([.. testApplications.Values], options.ArchitectureTests);
        // Goes on while the mutants are placed; the runners wait for whatever they need of it. Never fails.
        _ = testApplications.Count > 0 ? options.Precompiler?.PrepareAsync([.. testApplications.Values], [.. targets.Select(t => t.Name)]) : null;
        int nextId = 1;
        foreach (Target target in targets)
        {
            if (runTests && target.TestProjects.All(testFailures.ContainsKey))
            {
                target.Errors.Add($"{target.Name} was not mutated: none of its test projects can run.");
                continue;
            }

            MutationFilter filter = options.Filter;
            if (runTests)
            {
                (filter, target.BrowserTests) = CliApp.IncludeTestLibraryMutators(filter, target.TestProjects, steps);
            }

            target.ThreadedTests = TestLibraryMutators.HasThreadedTests(filter);
            try
            {
                MutationBuildResult result = await steps.StepAsync(
                    $"{label}: loading {Path.GetFileName(target.Path)} and placing mutants",
                    () => module.BuildAsync(new MutationBuildRequest(target.Path, target.Folder, filter)
                    {
                        FirstMutantId = nextId,
                        ArchitectureTestApplications = [.. target.TestProjects.Where(testApplications.ContainsKey).Select(t => testApplications[t]).Where(architecture.Applications.Contains)],
                    }, cancellationToken),
                    cancellationToken).ConfigureAwait(false);
                foreach (PhaseSample phase in result.Timings.Samples)
                {
                    steps.Detail(CliApp.TimingLine(phase.Name, phase.Duration, phase.Use).Trim());
                }

                foreach (string warning in result.Warnings)
                {
                    error.WriteLine($"warning: {target.Name}: {warning}");
                }

                foreach (string line in CliApp.EquivalentDetails(result.EquivalentMutants, target.Name + "/"))
                {
                    steps.Detail(line);
                }

                target.Result = result;
                target.Errors.AddRange(result.Errors);
                if (result.Mutants.Count > 0)
                {
                    nextId = result.Mutants.Max(m => m.Id) + 1;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                target.Errors.Add($"{target.Name} could not be loaded: {ex.Message}");
            }
        }

        if (ArchitectureTestSelection.Line(architecture, targets.Select(t => t.Result).OfType<MutationBuildResult>().SelectMany(r => r.Mutants)) is { } architectureLine)
        {
            steps.Line(architectureLine);
        }

        // 3. Test every project's mutants together.
        SchedulerResult? testing = null;
        Target[] mutated = [.. targets.Where(t => t.Mutated)];
        string cachePath = Path.Combine(options.OutputDirectory, "mutate-cache.json");
        if (runTests && mutated.Any(t => t.Result!.Mutants.Any(m => m.Status == MutantStatus.Pending)))
        {
            (int code, testing) = await TestAsync(context, mutated, usedTests, testApplications, testFailures, architecture, cachePath, cancellationToken).ConfigureAwait(false);
            if (code != CliApp.Success)
            {
                return code;
            }
        }

        // Failed test projects cost the projects they test.
        foreach (Target target in targets)
        {
            foreach (string test in target.TestProjects.Where(testFailures.ContainsKey))
            {
                target.Errors.Add($"{Path.GetFileNameWithoutExtension(test)}: {testFailures[test]}");
            }
        }

        // 4. One report over every project.
        MutationBuildResult[] results = [.. targets.Select(Final)];
        RunTimings timings = options.Scheduler.Timings!;
        MutationReport report = MutationReport.Create(CliApp.Version, context.StartedAt, host.Time.GetUtcNow(), results, options.Thresholds, testing, timings);
        // Source-generator output is not on disk: the reports read it from the builds.
        var generated = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (MutationBuildResult built in targets.Select(t => t.Result).OfType<MutationBuildResult>())
        {
            foreach ((string file, string text) in built.SourceTexts)
            {
                generated.TryAdd(file, text);
            }
        }

        Func<ReportProject, string, string?> readSource = (project, file) => generated.TryGetValue(file, out string? text) ? text : CliApp.ReadSource(project, file);
        List<string> reportPaths;
        using (timings.Measure("reports"))
        {
            reportPaths = await CliApp.WriteReportsAsync(report, options.Reporters, options.OutputDirectory, options.Thresholds, readSource, host.Variable, cancellationToken).ConfigureAwait(false);
        }

        context.Run.Report = report;
        context.Run.ReportPaths = reportPaths;
        context.Run.Testing = testing;
        WriteSummary(context, targets, report, reportPaths, testing);
        if (context.CommandLine.Has("--timings") || context.Config.Timings == true)
        {
            context.Output.Write(TimingsReport.Format(results, testing, timings, options.Scheduler.Concurrency, host.Time.GetElapsedTime(context.Start)));
        }

        if (options.Reporters.Contains(GitHubReporter.Name))
        {
            GitHubReporter.WriteAnnotations(report, context.Output, host.Variable, host.CurrentDirectory);
        }
        if (options.Reporters.Contains("dashboard"))
        {
            DashboardConfig dashboard = context.Config.Dashboard ?? new DashboardConfig();
            await CliApp.UploadToDashboardAsync(
                commandLine.Value("--dashboard-url") ?? dashboard.BaseUrl,
                commandLine.Value("--dashboard-project") ?? dashboard.Project,
                commandLine.Value("--dashboard-version") ?? dashboard.Version,
                commandLine.Value("--dashboard-module") ?? dashboard.Module,
                Path.GetDirectoryName(context.Solution)!,
                report,
                context.Output,
                error,
                readSource,
                host,
                cancellationToken).ConfigureAwait(false);
        }

        if (targets.Any(t => t.Errors.Count > 0))
        {
            foreach (Target failed in targets)
            {
                foreach (string message in failed.Errors.Take(20))
                {
                    error.WriteLine($"{failed.Name}: {message}");
                }
            }

            error.WriteLine($"{targets.Count(t => t.Errors.Count > 0)} of {targets.Count} project(s) failed; the report has the others' results.");
            return CliApp.Failure;
        }

        if (testing?.IncompleteReason is { } reason)
        {
            context.Run.Completion.MarkIncomplete(reason);
        }

        return context.Run.ScoreExitCode(report, options.Thresholds, error);
    }

    /// <summary>
    /// Which projects the filter keeps. A pattern is matched against the project's path relative to the solution's
    /// folder, its file name and its name; a leading <c>!</c> excludes. With no include pattern, every project is in.
    /// </summary>
    internal static Func<string, bool> ProjectFilter(IReadOnlyList<string> patterns, string solutionDirectory)
    {
        Glob[] include = [.. patterns.Where(p => !p.StartsWith('!')).Select(p => new Glob(p))];
        Glob[] exclude = [.. patterns.Where(p => p.StartsWith('!')).Select(p => new Glob(p[1..]))];
        return project =>
        {
            string[] forms = [Path.GetRelativePath(solutionDirectory, project), Path.GetFileName(project), Path.GetFileNameWithoutExtension(project)];
            return (include.Length == 0 || include.Any(g => forms.Any(g.IsMatch))) && !exclude.Any(g => forms.Any(g.IsMatch));
        };
    }

    private static async Task BuildTestsAsync(Context context, string[] testProjects, Dictionary<string, string> applications, Dictionary<string, string> failures, CancellationToken cancellationToken)
    {
        StepReporter steps = context.Steps;
        IReadOnlyDictionary<string, string> properties = context.Options.Properties;
        string label = $"mutate.net {CliApp.Version}";
        (int exitCode, string buildOutput) = await steps.StepAsync(
            $"{label}: building {Path.GetFileName(context.Solution)}",
            () => context.Host.BuildSolution(context.Solution, properties, cancellationToken, steps.Verbose ? steps.Detail : null),
            cancellationToken).ConfigureAwait(false);
        var remaining = new List<string>(testProjects);
        if (exitCode == 0)
        {
            string?[] paths = await Task.WhenAll(testProjects.Select(t => context.Host.BuiltTargetPath(t, properties, cancellationToken))).ConfigureAwait(false);
            for (int i = 0; i < testProjects.Length; i++)
            {
                if (paths[i] is { } path)
                {
                    applications[testProjects[i]] = path;
                    remaining.Remove(testProjects[i]);
                }
            }
        }
        else
        {
            steps.Line($"Building {Path.GetFileName(context.Solution)} failed; building the test projects one by one.");
            steps.Detail(buildOutput.Trim());
        }

        // Projects whose output was not found (or a solution that did not build) go through a build of their own,
        // which also explains a missing target framework choice.
        foreach (string testProject in remaining)
        {
            try
            {
                applications[testProject] = await steps.StepAsync(
                    $"{label}: building {Path.GetFileName(testProject)}",
                    () => context.Host.BuildTests(testProject, properties, cancellationToken, steps.Verbose ? steps.Detail : null),
                    cancellationToken).ConfigureAwait(false);
            }
            catch (InvalidOperationException ex)
            {
                failures[testProject] = ex.Message;
                context.Error.WriteLine(ex.Message);
            }
        }

        foreach ((string testProject, string application) in applications.ToArray())
        {
            if (context.Host.Components.MissingForTests(application) is { } missing)
            {
                applications.Remove(testProject);
                failures[testProject] = missing;
                context.Error.WriteLine(missing);
            }
            else if (await context.Options.RunSettings.FindAsync(testProject, application, steps).ConfigureAwait(false) is { } settingsError)
            {
                applications.Remove(testProject);
                failures[testProject] = settingsError;
                context.Error.WriteLine(settingsError);
            }
        }
    }

    private static async Task<(int Code, SchedulerResult? Testing)> TestAsync(
        Context context,
        Target[] mutated,
        string[] testProjects,
        Dictionary<string, string> applications,
        Dictionary<string, string> failures,
        ArchitectureTestSelection architecture,
        string cachePath,
        CancellationToken cancellationToken)
    {
        CommandLine commandLine = context.CommandLine;
        SchedulerOptions baseOptions = context.Options.Scheduler;
        StepReporter steps = context.Steps;
        Mutant[] mutants = [.. mutated.SelectMany(t => t.Result!.Mutants)];
        int mutantCount = mutants.Max(m => m.Id);

        // Which project each mutant id belongs to.
        Dictionary<int, int> projectOf = mutated.SelectMany((t, index) => t.Result!.Mutants.Select(m => (m.Id, index))).ToDictionary(p => p.Id, p => p.index);

        // One runner per test project, over a sandbox with every mutated assembly its output holds.
        TestSandbox.TryDeleteDirectory(Path.Combine(context.Options.OutputDirectory, "work"));
        TestFilter? commandLineFilter = context.Options.TestFilter;
        RunSettingsSelection runSettings = context.Options.RunSettings;
        var fingerprints = new TestFingerprints();
        var runners = new List<IsolatedRunner>();
        var reaches = new List<HashSet<int>>();
        foreach (string testProject in testProjects)
        {
            if (!applications.TryGetValue(testProject, out string? application))
            {
                continue;
            }

            string outputFolder = Path.GetDirectoryName(application)!;
            var reached = new HashSet<int>(Enumerable.Range(0, mutated.Length).Where(i => File.Exists(Path.Combine(outputFolder, Path.GetFileName(mutated[i].Result!.ArtifactPath!)))));
            if (reached.Count == 0)
            {
                continue;
            }

            RunSettings? settings = runSettings.For(application);
            TestFilter? testFilter = runSettings.Filter(commandLineFilter, application);
            string[] assemblies = [.. reached.Select(i => mutated[i].Result!.ArtifactPath!)];
            steps.Detail($"test project: {testProject} ({string.Join(", ", reached.Select(i => mutated[i].Name))})");
            runners.Add(new IsolatedRunner(testProject, context.Host.DotnetRunner(new MtpTestRunnerOptions
            {
                TestApplicationPath = application,
                MutatedAssemblyPaths = assemblies,
                MutantCount = mutantCount,
                WorkingDirectory = Path.Combine(context.Options.OutputDirectory, "work", runners.Count.ToString(CultureInfo.InvariantCulture)),
                Concurrency = baseOptions.Concurrency,
                MaxConcurrency = baseOptions.MaxConcurrency,
                Fingerprint = test => fingerprints.Compute(test.FilePath, test.LineStart),
                KeepWorkingDirectory = commandLine.Has("--keep-work"),
                TestFilter = testFilter,
                RunSettings = settings,
                PropertySeed = context.Options.PropertySeed,
                HitCountsVary = mutated.Any(t => t.ThreadedTests || t.BrowserTests),
                Precompiler = context.Options.Precompiler,
                PlaywrightTimeout = context.Options.PlaywrightTimeout,
                PlaywrightTimeoutSet = CliApp.PlaywrightTimeoutPrinter(steps, application, context.Options.PlaywrightTimeout),
                PropertyInputsFixed = CliApp.PropertyInputsPrinter(steps, application, context.Options.PropertySeed),
                LeaveOut = architecture.For(application),
                CoverageProgress = CliApp.CoverageProgressPrinter(steps, testFilter is null ? null : RunSettingsSelection.DescribeFilter(commandLineFilter, settings, withExpression: false), context.Host.Time),
                Timings = baseOptions.Timings,
            })));
            reaches.Add(reached);
            if (architecture.RunnerFor(application, [.. mutated.Select(t => t.Result!)], Path.Combine(context.Options.OutputDirectory, "work", runners.Count.ToString(CultureInfo.InvariantCulture)), baseOptions, commandLine.Has("--keep-work"), testFilter, fingerprints, settings, context.Host) is { } architectureRunner)
            {
                runners.Add(new IsolatedRunner(testProject, architectureRunner));
                reaches.Add(reached);
            }
        }

        if (runners.Count == 0)
        {
            return (CliApp.Success, null);
        }

        // --since: a mutant is in scope when its file, or a test that covers it, changed.
        string? since = commandLine.Value("--since") ?? context.Config.Since;
        Func<Mutant, IReadOnlyList<TestCoverage>, bool>? inScope = null;
        if (since is not null)
        {
            HashSet<string> changed;
            try
            {
                changed = await GitChanges.SinceAsync(Path.GetDirectoryName(context.Solution)!, since, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                context.Error.WriteLine($"--since {since}: {ex.Message}");
                return (CliApp.UsageError, null);
            }

            inScope = (mutant, tests) =>
                changed.Contains(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(mutated[projectOf[mutant.Id]].Path)!, mutant.FilePath)))
                || tests.Any(t => t.SourceFile is { } file && changed.Contains(Path.GetFullPath(file)));
        }

        // The result cache, or the portable incremental file. Its verdicts are keyed by each mutant's code and the
        // tests that cover it, so one file serves every project of the solution.
        string? incrementalPath = CliApp.ResolveIncrementalFile(commandLine, context.Config, context.BaseDirectory, context.Host);
        bool force = commandLine.Has("--force");
        ResultCache? cache = null;
        if (!commandLine.Has("--no-result-cache"))
        {
            if (force)
            {
                steps.Line("--force: testing every mutant; earlier results are not reused");
                cache = ResultCache.Empty();
            }
            else if (incrementalPath is not null && File.Exists(incrementalPath))
            {
                cache = await ResultCache.LoadAsync(incrementalPath, cancellationToken).ConfigureAwait(false);
                steps.Line($"Incremental file: {context.Host.RelativeToCurrent(incrementalPath)} has {cache.Count} verdicts");
            }
            else
            {
                cache = await ResultCache.LoadAsync(cachePath, cancellationToken).ConfigureAwait(false);
                if (incrementalPath is not null)
                {
                    steps.Line($"Incremental file: {context.Host.RelativeToCurrent(incrementalPath)} not found; it is written at the end");
                }
            }
        }

        SchedulerOptions options = context.Options.ForRun(mutated.Any(t => t.ThreadedTests), cache, inScope, since, context.Run.Completion, "csharp", mutated.Any(t => t.BrowserTests));

        int pending = mutants.Count(m => m.Status == MutantStatus.Pending);
        int lastShown = 0;
        steps.Live?.Mutants(mutants);
        var progress = new CliApp.SyncProgress<SchedulerProgress>(p =>
        {
            steps.Live?.Report(p);
            if (p.Last is null && CliApp.AutoConcurrencyLine(p, options.Concurrency) is { } line)
            {
                steps.Line(line);
            }

            if (p.Total == 0)
            {
                return;
            }

            int percent = p.Done * 100 / p.Total;
            if (percent >= lastShown + 25 || p.Done == p.Total)
            {
                lastShown = percent;
                steps.Line($"  {p.Done}/{p.Total} tested");
            }
        });

        // The concurrency budget is the run's, not each project's: at most that many mutants run at once over every
        // test project, and no more coverage passes than that run side by side.
        SchedulerResult testing;
        // Id 0 is the original code, which belongs to no project: the composite then runs every runner it asks for.
        await using (var runner = new CompositeTestRunner(runners, (id, index) => projectOf.TryGetValue(id, out int project) && reaches[index].Contains(project), baseOptions.Concurrency))
        {
            try
            {
                testing = await steps.StepAsync(
                    $"mutate.net {CliApp.Version}: testing {pending} mutants of {mutated.Length} project(s) with {runners.Select(r => r.TestProject).Distinct(StringComparer.OrdinalIgnoreCase).Count()} test project(s), {options.Concurrency} host(s) at once",
                    () => MutantScheduler.RunAsync(mutants, runner, options, progress, cancellationToken),
                    cancellationToken).ConfigureAwait(false);
            }
            catch (HostFailedException ex)
            {
                context.Error.WriteLine(ex.Message);
                return (CliApp.Failure, null);
            }
            catch (NoTestsSelectedException ex)
            {
                context.Error.WriteLine($"{runSettings.DescribeFilter(commandLineFilter, applications.Values)} matches none of the {ex.Discovered} tests found. Check the names with 'dotnet test --list-tests', or loosen the filter.");
                return (CliApp.UsageError, null);
            }
        }

        foreach (IsolatedRunner failed in runners.Where(r => r.Failure is not null))
        {
            failures[failed.TestProject] = failed.Failure!;
        }

        if (cache is not null)
        {
            await cache.SaveAsync(cachePath, mutants, cancellationToken).ConfigureAwait(false);
            if (incrementalPath is not null)
            {
                await cache.SaveAsync(incrementalPath, mutants, cancellationToken).ConfigureAwait(false);
                context.Output.WriteLine($"Incremental file: wrote {context.Host.RelativeToCurrent(incrementalPath)}: {testing.Reused} verdicts reused, {testing.Tested} tested");
            }
        }

        return (CliApp.Success, testing);
    }

    /// <summary>The project's result for the report, with every error the run recorded against it.</summary>
    private static MutationBuildResult Final(Target target) => target.Result is { } result
        ? new MutationBuildResult
        {
            ProjectName = result.ProjectName,
            ProjectPath = result.ProjectPath,
            Language = result.Language,
            Mutants = result.ArtifactPath is null ? [] : result.Mutants,
            EquivalentMutants = result.ArtifactPath is null ? [] : result.EquivalentMutants,
            ArtifactPath = result.ArtifactPath,
            Errors = target.Errors,
            Timings = result.Timings,
            LoadedFromCache = result.LoadedFromCache,
        }
        : new MutationBuildResult
        {
            ProjectName = target.Name,
            ProjectPath = target.Path,
            Language = "csharp",
            Mutants = [],
            Errors = target.Errors,
            Timings = new PhaseTimings(),
        };

    private static void WriteSummary(Context context, List<Target> targets, MutationReport report, IReadOnlyList<string> reportPaths, SchedulerResult? testing)
    {
        var text = new StringBuilder();
        MutationScore score = report.Score;
        int width = Math.Max(8, targets.Max(t => t.Name.Length));
        text.AppendLine(CultureInfo.InvariantCulture, $"Solution  {Path.GetFileName(context.Solution)}, {targets.Count} project(s)");
        foreach (ReportProject project in report.Projects)
        {
            MutationScore own = MutationScore.From(project.Files.SelectMany(f => f.Mutants));
            string state = project.Errors.Count > 0 ? "  FAILED" : "";
            text.AppendLine(CultureInfo.InvariantCulture, $"  {project.Name.PadRight(width)}  {own.Total,5} mutants  {own.Killed,5} killed  {own.Survived,5} survived  score {CliApp.Percent(own.Score),6}{state}");
        }

        EquivalentMutant[] equivalent = [.. report.Projects.SelectMany(p => p.EquivalentMutants ?? [])];
        if (equivalent.Length > 0)
        {
            text.AppendLine(CliApp.EquivalentLine(equivalent));
        }

        if (testing is null)
        {
            text.AppendLine(CultureInfo.InvariantCulture, $"Mutants   {score.Total} placed (not counted: {score.CompileError} compile errors, {score.Ignored} ignored)");
        }
        else
        {
            text.Append(CliApp.ScoreLines(score, context.Options.Thresholds));
            text.AppendLine(CultureInfo.InvariantCulture, $"Tests     {testing.Tests}, {testing.Tested} mutants tested, {testing.Reused} reused from earlier runs{(testing.OutOfScope > 0 ? $", {testing.OutOfScope} unchanged and skipped" : "")}");
            if (CliApp.IncompleteLine(testing) is { } incomplete)
            {
                text.AppendLine(incomplete);
            }

            if (ReportFormats.StaticLine(report.Projects.SelectMany(p => p.Files.SelectMany(f => f.Mutants))) is { } statics)
            {
                text.AppendLine(CultureInfo.InvariantCulture, $"Static    {statics}");
            }

            if (CliApp.ConfirmLine(testing) is { } confirm)
            {
                text.AppendLine(CultureInfo.InvariantCulture, $"Confirmed {confirm}");
            }

            var survivors = report.Projects
                .SelectMany(p => p.Files.SelectMany(f => f.Mutants.Where(m => m.Status == MutantStatus.Survived).Select(m => (Project: p.Name, File: f.Path, Mutant: m))))
                .ToList();
            if (survivors.Count > 0)
            {
                text.AppendLine();
                text.AppendLine("Survived:");
                foreach (var (project, file, mutant) in survivors.Take(20))
                {
                    text.AppendLine(CultureInfo.InvariantCulture, $"  {project}/{file}:{mutant.Location.StartLine}  {mutant.OriginalText} -> {mutant.ReplacementText}  ({mutant.MutatorId})");
                }
            }
        }

        text.AppendLine();
        text.AppendLine("Timings:");
        foreach (Target target in targets.Where(t => t.Result is not null))
        {
            text.AppendLine(CultureInfo.InvariantCulture, $"  {target.Name}");
            foreach (PhaseSample phase in target.Result!.Timings.Samples)
            {
                text.AppendLine("  " + CliApp.TimingLine(phase.Name, phase.Duration, phase.Use));
            }
        }

        if (testing is not null)
        {
            text.AppendLine(CliApp.TimingLine("coverage", testing.CoverageTime, testing.CoverageUse));
            text.AppendLine(CliApp.TimingLine("mutants", testing.MutantTime, testing.MutantUse));
        }

        text.AppendLine(CliApp.TimingLine("total", context.Host.Time.GetElapsedTime(context.Start), ResourceUse.Now()));
        text.AppendLine();
        foreach (string reportPath in reportPaths)
        {
            text.AppendLine(CultureInfo.InvariantCulture, $"Report            {reportPath}");
        }

        context.Output.Write(text.ToString());
    }

    /// <summary>
    /// One test project's runner, kept from taking the whole run down: when its tests fail with no mutant active, or
    /// its host does not start, it records why and offers no tests, so only the projects it tests are affected.
    /// </summary>
    internal sealed class IsolatedRunner(string testProject, ITestRunner inner) : ITestRunner
    {
        public string TestProject { get; } = testProject;

        public string? Failure { get; private set; }

        public async Task<CoverageResult> RunCoveragePassAsync(CancellationToken cancellationToken)
        {
            try
            {
                CoverageResult coverage = await inner.RunCoveragePassAsync(cancellationToken).ConfigureAwait(false);
                string[] failing = [.. coverage.Tests.Where(t => !t.Passed).Select(t => t.DisplayName)];
                if (failing.Length == 0)
                {
                    return coverage;
                }

                Failure = new BaselineFailedException(failing).Message + ". Fix the failing tests first: a mutant can only be judged against a passing test suite.";
            }
            catch (Exception ex) when (ex is HostFailedException or HostTimeoutException or InvalidOperationException or IOException)
            {
                Failure = ex.Message;
            }

            return new CoverageResult([], []);
        }

        public Task<MutantRunResult> RunMutantAsync(int mutantId, IReadOnlyList<string> testIds, TimeSpan timeout, bool freshHost, CancellationToken cancellationToken) =>
            inner.RunMutantAsync(mutantId, testIds, timeout, freshHost, cancellationToken);

        public Task<MutantRunResult> RunMutantAsync(int mutantId, IReadOnlyList<string> testIds, TimeSpan timeout, bool freshHost, int hitLimit, CancellationToken cancellationToken) =>
            inner.RunMutantAsync(mutantId, testIds, timeout, freshHost, hitLimit, cancellationToken);

        // A runner whose coverage pass failed ran no mutant, so it has no verdict to doubt.
        public Task<IReadOnlyCollection<int>> FindDoubtfulVerdictsAsync(CancellationToken cancellationToken) =>
            Failure is null ? inner.FindDoubtfulVerdictsAsync(cancellationToken) : Task.FromResult<IReadOnlyCollection<int>>([]);

        public ValueTask DisposeAsync() => inner.DisposeAsync();
    }
}
