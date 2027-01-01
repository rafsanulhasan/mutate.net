using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Xml.Linq;
using MutateNet.Core;
using MutateNet.CSharp;
using MutateNet.CSharp.Il;
using MutateNet.FSharp;
using MutateNet.Mtp;
using MutateNet.Mtp.Dependencies;

namespace MutateNet.Cli;

/// <summary>
/// A run over several C# and F# projects: those of a solution, or a list. They are built once; each project that is not a
/// test project is loaded (through one shared MSBuild workspace) and mutated with its own range of mutant ids; then every test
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
        ProjectSelection Selection,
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

        /// <summary>What to mutate in F# projects; <see cref="Options"/> has the filter of the C# ones.</summary>
        public required MutationFilter FSharpFilter { get; init; }

        /// <summary>The settings for F#, whose test projects can be others than those for C#.</summary>
        public required MutateConfig FSharpConfig { get; init; }

        /// <summary>The solution, or null for a list of projects.</summary>
        public string? Solution => Selection.Solution;

        /// <summary>The folder that --project-filter's paths start from, and that git and the dashboard look at.</summary>
        public string Directory => Selection.Folder;

        /// <summary>What the run's lines call its projects.</summary>
        public string Name => Solution is null ? "the projects given" : Path.GetFileName(Solution);
    }

    /// <summary>A project to mutate and what the run learned about it.</summary>
    private sealed class Target(string path, string folder)
    {
        public string Path { get; } = path;

        public string Name { get; init; } = System.IO.Path.GetFileNameWithoutExtension(path);

        /// <summary>The framework it is mutated for, when its tests load several; each of them is a target.</summary>
        public TargetFramework? Framework { get; init; }

        /// <summary>The builds of <see cref="TestProjects"/> that load it.</summary>
        public List<TestBuild> Tests { get; } = [];

        public bool FSharp { get; } = FSharpLanguageModule.IsProject(path);

        /// <summary>Its own folder under the output directory, for the mutated assembly.</summary>
        public string Folder { get; } = folder;

        public List<string> TestProjects { get; } = [];

        public List<string> Errors { get; } = [];

        public MutationBuildResult? Result { get; set; }

        /// <summary>Its tests run threads of their own or measure time.</summary>
        public bool ThreadedTests { get; set; }

        /// <summary>Some of its tests drive a browser with Playwright.</summary>
        public bool BrowserTests { get; set; }

        /// <summary>The file name of its assembly; without a build, what the project file says.</summary>
        public string AssemblyName => System.IO.Path.GetFileName(Result?.ArtifactPath) ?? $"{FrameworkRun.AssemblyName(Path)}.dll";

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
        string? solution = context.Solution;
        string filterDirectory = solution is null ? context.BaseDirectory : context.Directory;
        string label = $"mutate.net {CliApp.Version}";

        if (Projects(context, filterDirectory) is not { } dotnet)
        {
            return CliApp.UsageError;
        }

        string[] testProjects = [.. dotnet.Where(TestProjects.LooksLikeTestProject)];
        IEnumerable<string> patterns = commandLine.Values("--project-filter").Count > 0 ? commandLine.Values("--project-filter") : config.ProjectFilter;
        Func<string, bool> selected = ProjectFilter(
            [.. patterns.SelectMany(p => p.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))],
            filterDirectory);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var targets = new List<Target>();
        foreach (string project in dotnet.Except(testProjects, StringComparer.OrdinalIgnoreCase))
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
        IReadOnlyList<string> named = ProjectSelection.Tests(commandLine, config, context.BaseDirectory, host.CurrentDirectory, out string? testsError);
        IReadOnlyList<string> namedForFSharp = ProjectSelection.Tests(commandLine, context.FSharpConfig, context.BaseDirectory, host.CurrentDirectory, out string? fsharpTestsError);
        testsError ??= fsharpTestsError;
        if (testsError is not null)
        {
            error.WriteLine(testsError);
            return CliApp.UsageError;
        }

        IReadOnlyList<string> CandidatesFor(IReadOnlyList<string> given, bool fsharp) =>
            given.Count > 0 ? given : solution is not null ? testProjects : FindTests(context, [.. targets.Where(t => t.FSharp == fsharp)]);
        IReadOnlyList<string> forCSharp = targets.Any(t => !t.FSharp) ? CandidatesFor(named, fsharp: false) : [];
        IReadOnlyList<string> forFSharp = targets.Any(t => t.FSharp) ? CandidatesFor(namedForFSharp, fsharp: true) : [];
        string[] candidates = [.. forCSharp.Union(forFSharp, StringComparer.OrdinalIgnoreCase)];
        bool IsNamed(string test) => named.Concat(namedForFSharp).Contains(test, StringComparer.OrdinalIgnoreCase);
        Dictionary<string, IReadOnlySet<string>> closures = candidates.ToDictionary(t => t, TestProjects.ReferenceClosure, StringComparer.OrdinalIgnoreCase);
        foreach (Target target in targets)
        {
            target.TestProjects.AddRange((target.FSharp ? forFSharp : forCSharp).Where(t => closures[t].Contains(target.Path)));
        }

        foreach (string unused in runTests ? candidates.Where(t => IsNamed(t) && !targets.Any(p => closures[t].Contains(p.Path))) : [])
        {
            steps.Line($"{Path.GetFileNameWithoutExtension(unused)} references none of the projects to mutate; not run.");
        }

        steps.Detail($"config: {context.ConfigFiles}");
        if (solution is not null)
        {
            steps.Detail($"solution: {solution}");
        }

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
                ? $"No project in {context.Name} has a test project that references it. Check --project-filter, or pass --no-test to only build mutants."
                : $"No project in {context.Name} to mutate. Check --project-filter.");
            return CliApp.UsageError;
        }

        string[] usedTests = [.. candidates.Where(t => targets.Any(p => p.TestProjects.Contains(t, StringComparer.OrdinalIgnoreCase)))];
        IReadOnlyList<TestBuild> testBuilds = [];
        if (runTests)
        {
            (IReadOnlyList<TestBuild>? planned, string? frameworkError) = await FrameworkRun.PlanAsync(usedTests, FrameworkRun.Asked(commandLine, config), options.Properties, host, steps, cancellationToken);
            if (planned is null)
            {
                error.WriteLine(frameworkError);
                return CliApp.UsageError;
            }

            testBuilds = planned;
        }

        foreach (Target target in targets)
        {
            steps.Detail($"project: {target.Path}{(runTests ? $" (tests: {string.Join(", ", target.TestProjects.Select(Path.GetFileNameWithoutExtension))})" : "")}");
        }

        steps.Line($"{label}: {(solution is null ? "" : context.Name + ": ")}mutating {targets.Count} project(s){(runTests ? $" with {usedTests.Length} test project(s)" : "")}");

        // 1. Build: the whole solution once, then read each test project's output path. Should the solution not
        // build, the test projects build one by one, so a broken project only costs the projects that need it.
        var testApplications = new Dictionary<TestBuild, string>();
        var testFailures = new Dictionary<TestBuild, string>();
        if (runTests)
        {
            using (context.Options.Scheduler.Timings?.Measure("build tests"))
            {
                options.RunSettings.Prepare(testBuilds, options.Properties, host, cancellationToken);
                await BuildTestsAsync(context, usedTests, testBuilds, testApplications, testFailures, cancellationToken);
            }
        }
        else if (targets.Any(t => TestProjects.References(t.Path).Count > 0))
        {
            string whole = solution ?? await WriteSolutionAsync(context, "mutated.slnx", [.. targets.Select(t => t.Path)], cancellationToken);
            await BuildReferencesAsync(whole, solution is null ? $"{targets.Count} projects" : context.Name, options.Properties, steps, host, cancellationToken);
        }

        int projects = targets.Count;
        targets = [.. targets.SelectMany(t => ForFrameworks(t, testBuilds, testApplications))];

        // 2. Load and mutate each project, one after another through one workspace, with ids that do not overlap.
        using var session = new MutateNet.CSharp.Loading.ProjectLoadSession();
        var moduleOptions = new DotnetModuleOptions(FrameworkRun.WithoutFramework(options.Properties), UseInputsCache: !commandLine.Has("--no-cache"), context.IlMutation, session);
        ILanguageModule? csharp = targets.Any(t => !t.FSharp) ? host.CSharp(moduleOptions) : null;
        ILanguageModule? fsharp = targets.Any(t => t.FSharp) ? host.FSharp(moduleOptions) : null;
        var architecture = ArchitectureTestSelection.Find([.. testApplications.Values], options.ArchitectureTests);
        await using CodeCoverageRun? codeCoverage = CodeCoverageRun.Start(
            testBuilds.Where(testApplications.ContainsKey).Select(t => (testApplications[t], (IReadOnlyList<string>)[.. targets.Where(p => p.Tests.Contains(t)).Select(p => p.Path)])),
            new CodeCoverageRun.Settings(options, architecture, commandLine.Has("--keep-work")),
            host,
            cancellationToken);
        if (options.Precompiler is { } precompiler)
        {
            // Goes on while the mutants are placed; the runners wait for whatever they need of it.
            _ = host.Precompile(precompiler, [.. testApplications.Values], [.. targets.Select(t => Path.GetFileNameWithoutExtension(t.Path))]);
        }

        int nextId = 1;
        var leftOut = new LeftOutMutants(host.CurrentDirectory);
        foreach (Target target in targets)
        {
            if (runTests && target.Tests.All(testFailures.ContainsKey))
            {
                target.Errors.Add($"{target.Name} was not mutated: none of its test projects can run.");
                continue;
            }

            MutationFilter filter = target.FSharp ? context.FSharpFilter : options.Filter;
            if (runTests && target.FSharp)
            {
                target.BrowserTests = TestLibraryMutators.HasBrowserTests(TestLibraryMutators.Detect(target.TestProjects)); // F# has no mutators for them
            }
            else if (runTests)
            {
                (filter, target.BrowserTests) = CliApp.IncludeTestLibraryMutators(filter, target.TestProjects, steps);
            }

            target.ThreadedTests = TestLibraryMutators.HasThreadedTests(filter);
            try
            {
                MutationBuildResult result = await steps.StepAsync(
                    $"{label}: loading {Path.GetFileName(target.Path)} and placing mutants",
                    () => (target.FSharp ? fsharp! : csharp!).BuildAsync(new MutationBuildRequest(target.Path, target.Folder, filter)
                    {
                        FirstMutantId = nextId,
                        Frameworks = FrameworkRun.Selection([.. target.Tests.Where(testApplications.ContainsKey).Select(t => testApplications[t])], options.Properties, FrameworkRun.Asked(commandLine, config)),
                        ArchitectureTestApplications = [.. target.Tests.Where(testApplications.ContainsKey).Select(t => testApplications[t]).Where(architecture.Applications.Contains)],
                    }, cancellationToken),
                    cancellationToken);
                foreach (PhaseSample phase in result.Timings.Samples)
                {
                    steps.Detail(CliApp.TimingLine(phase.Name, phase.Duration, phase.Use).Trim());
                }

                if (target.Framework is null)
                {
                    FrameworkRun.Tell(result, steps);
                }

                foreach (string warning in result.Warnings)
                {
                    error.WriteLine($"warning: {target.Name}: {warning}");
                }

                foreach (string line in CliApp.EquivalentDetails(result.EquivalentMutants, target.Name + "/"))
                {
                    steps.Detail(line);
                }

                target.Result = leftOut.Apply(result, filter);
                target.Errors.AddRange(result.Errors);
                nextId = Math.Max(nextId, result.LastMutantId + 1);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                target.Errors.Add($"{target.Name} could not be loaded: {ex.Message}");
            }
        }

        foreach (IGrouping<string, Target> several in targets.Where(t => t is { Framework: not null, Result: not null }).GroupBy(t => t.Path, StringComparer.OrdinalIgnoreCase))
        {
            FrameworkRun.Tell([.. several.Select(t => t.Result!)], steps);
        }

        if (ArchitectureTestSelection.Line(architecture, targets.Select(t => t.Result).OfType<MutationBuildResult>().SelectMany(r => r.Mutants)) is { } architectureLine)
        {
            steps.Line(architectureLine);
        }

        foreach (Target target in targets)
        {
            context.Run.Patterns.Look(
                target.FSharp ? context.FSharpFilter.IncludeFiles : options.Filter.IncludeFiles,
                Path.GetDirectoryName(target.Path)!,
                target.FSharp ? "fsharp" : "csharp",
                target.Result?.Mutants.Select(m => m.FilePath) ?? []);
        }

        if (!context.Run.IsPart && !CliApp.CheckPatterns(context.Run, error))
        {
            return CliApp.UsageError;
        }

        if (!leftOut.Check(error))
        {
            return CliApp.UsageError;
        }

        // 3. Test every project's mutants together.
        SchedulerResult? testing = null;
        Target[] mutated = [.. targets.Where(t => t.Mutated)];
        string cachePath = Path.Combine(options.OutputDirectory, "mutate-cache.json");
        if (runTests && mutated.Any(t => t.Result!.Mutants.Any(m => m.Status == MutantStatus.Pending)))
        {
            try
            {
                (int code, testing) = await TestAsync(context, targets, mutated, testBuilds, testApplications, testFailures, architecture, cachePath, cancellationToken);
                if (code != CliApp.Success)
                {
                    return code;
                }
            }
            finally
            {
                CliApp.DeleteEmptyWork(options.OutputDirectory);
            }
        }

        // Failed test projects cost the projects they test.
        foreach (Target target in targets)
        {
            foreach (TestBuild test in target.Tests.Where(testFailures.ContainsKey))
            {
                target.Errors.Add($"{test.Name}: {testFailures[test]}");
            }
        }

        // 4. One report over every project.
        MutationBuildResult[] results = [.. targets.GroupBy(t => t.Path, StringComparer.OrdinalIgnoreCase).Select(g => Final([.. g]))];
        RunTimings timings = options.Scheduler.Timings!;
        Dictionary<string, CodeCoverage>? coverage = codeCoverage is null ? null : await CliApp.CoverageOfAsync(codeCoverage, testing, steps, cancellationToken);
        MutationReport report = MutationReport.Create(CliApp.Version, context.StartedAt, host.Time.GetUtcNow(), results, options.Thresholds, testing, timings, coverage);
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
            reportPaths = await CliApp.WriteReportsAsync(report, options.Reporters, options.OutputDirectory, options.Thresholds, readSource, host.Variable, testing is null ? cancellationToken : CancellationToken.None);
        }

        context.Run.Report = report;
        context.Run.ReportPaths = reportPaths;
        context.Run.Testing = testing;
        context.Run.ReadSource = readSource;
        WriteSummary(context, targets, report, reportPaths, testing);
        if (context.CommandLine.Has("--timings") || context.Config.Timings == true)
        {
            context.Output.Write(TimingsReport.Format(results, testing, timings, options.Scheduler.Concurrency, host.Time.GetElapsedTime(context.Start)));
        }

        if (testing is not { Stopped: true })
        {
            await CliApp.PublishAsync(report, options.Reporters, commandLine, config, context.Directory, readSource, context.Output, error, host, cancellationToken);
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

            error.WriteLine($"{targets.Where(t => t.Errors.Count > 0).Select(t => t.Path).Distinct().Count()} of {projects} project(s) failed; the report has the others' results.");
            return CliApp.Failure;
        }

        if (testing?.IncompleteReason is { } reason)
        {
            context.Run.Completion.MarkIncomplete(reason);
        }

        return context.Run.ScoreExitCode(report, options.Thresholds, error);
    }

    /// <summary>The run's C# and F# projects, test projects of a solution included; null, once it said why, when there are none to run.</summary>
    private static IReadOnlyList<string>? Projects(Context context, string directory)
    {
        IReadOnlyList<string> given = context.Selection.Dotnet;
        if (context.Solution is not { } solution)
        {
            return given;
        }

        IReadOnlyList<string> listed;
        try
        {
            listed = SolutionFile.ReadProjects(solution);
        }
        catch (Exception ex) when (ex is System.Xml.XmlException or IOException or UnauthorizedAccessException)
        {
            context.Error.WriteLine($"{context.Name}: {ex.Message}");
            return null;
        }

        string? noFSharp = context.Host.Components.MissingMessage("fsharp");
        var projects = new List<string>();
        foreach (string project in listed)
        {
            string name = Path.GetFileName(project);
            if (!File.Exists(project))
            {
                context.Steps.Line($"{context.Name} lists {Path.GetRelativePath(directory, project)}, which does not exist; skipped.");
            }
            else if (!CliApp.IsDotnet(project))
            {
                context.Steps.Detail($"skipped {name}: only C# and F# projects are mutated");
            }
            else if (FSharpLanguageModule.IsProject(project) && noFSharp is not null && !TestProjects.LooksLikeTestProject(project))
            {
                context.Steps.Line($"skipped {name}: {noFSharp}");
            }
            else
            {
                projects.Add(project);
            }
        }

        if (given.Count == 0)
        {
            return projects;
        }

        // Projects named together with the solution: only those are mutated, and the solution's test projects are theirs.
        if (given.FirstOrDefault(g => !projects.Contains(g, StringComparer.OrdinalIgnoreCase)) is { } stranger)
        {
            context.Error.WriteLine($"{context.Name} does not list {Path.GetRelativePath(directory, stranger)}. Leave the solution out to run the projects on their own.");
            return null;
        }

        return [.. projects.Where(p => TestProjects.LooksLikeTestProject(p) || given.Contains(p, StringComparer.OrdinalIgnoreCase))];
    }

    /// <summary>The test projects of a list: those named among the projects, and the ones found for each project that none of them references.</summary>
    private static List<string> FindTests(Context context, List<Target> targets)
    {
        var found = new List<string>(context.Selection.TestProjects);
        var covered = new HashSet<string>(found.SelectMany(TestProjects.ReferenceClosure), StringComparer.OrdinalIgnoreCase);
        foreach (Target target in targets.Where(t => !covered.Contains(t.Path)))
        {
            found.AddRange(TestProjects.Find(target.Path, context.Steps.Detail));
        }

        return [.. found.Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>
    /// Builds what a run without tests mutates: a project's mutants are compiled against the assemblies of the projects it
    /// references, and those are not there, or are old ones, before a build. A failure is told, and the projects that load
    /// without it go on.
    /// </summary>
    internal static async Task BuildReferencesAsync(string path, string name, IReadOnlyDictionary<string, string> properties, StepReporter steps, CliHost host, CancellationToken cancellationToken)
    {
        (int exitCode, string buildOutput) = await steps.StepAsync(
            $"mutate.net {CliApp.Version}: building {name}",
            () => host.BuildSolution(path, properties, cancellationToken, steps.Verbose ? steps.Detail : null),
            cancellationToken);
        if (exitCode != 0)
        {
            steps.Line($"Building {name} failed; projects that need what did not build cannot be mutated.");
            steps.Detail(buildOutput.Trim());
        }
    }

    private static async Task<string> WriteSolutionAsync(Context context, string fileName, string[] projects, CancellationToken cancellationToken)
    {
        string path = Path.Combine(context.Options.OutputDirectory, "projects", fileName);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var document = new XElement("Solution", projects.Select(t => new XElement("Project", new XAttribute("Path", t.Replace('\\', '/')))));
        await File.WriteAllTextAsync(path, document.ToString(), cancellationToken);
        return path;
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

    private static async Task BuildTestsAsync(Context context, string[] testProjects, IReadOnlyList<TestBuild> builds, Dictionary<TestBuild, string> applications, Dictionary<TestBuild, string> failures, CancellationToken cancellationToken)
    {
        StepReporter steps = context.Steps;
        IReadOnlyDictionary<string, string> properties = context.Options.Properties;
        string label = $"mutate.net {CliApp.Version}";
        var remaining = new List<TestBuild>(builds);
        // A list of projects builds through a solution of its test projects, so that what they share builds once. A
        // single test project needs none.
        if (context.Solution is not null || testProjects.Length > 1)
        {
            string solution = context.Solution ?? await WriteSolutionAsync(context, "tests.slnx", testProjects, cancellationToken);
            string name = context.Solution is null ? $"{testProjects.Length} test projects" : context.Name;
            (int exitCode, string buildOutput) = await steps.StepAsync(
                $"{label}: building {name}",
                () => context.Host.BuildSolution(solution, properties, cancellationToken, steps.Verbose ? steps.Detail : null),
                cancellationToken);
            if (exitCode == 0)
            {
                string?[] paths = await Task.WhenAll(builds.Select(b => context.Host.BuiltTargetPath(b.Project, b.Properties(properties), cancellationToken)));
                for (int i = 0; i < builds.Count; i++)
                {
                    if (paths[i] is { } path)
                    {
                        applications[builds[i]] = path;
                        remaining.Remove(builds[i]);
                    }
                }
            }
            else
            {
                steps.Line($"Building {name} failed; building the test projects one by one.");
                steps.Detail(buildOutput.Trim());
            }
        }

        // Projects whose output was not found (or a solution that did not build) go through a build of their own,
        // which also explains a missing target framework choice.
        foreach (TestBuild build in remaining)
        {
            try
            {
                applications[build] = await steps.StepAsync(
                    $"{label}: building {Path.GetFileName(build.Project)}{(build.Framework is null ? "" : $" for {build.Framework}")}",
                    () => context.Host.BuildTests(build.Project, build.Properties(properties), cancellationToken, steps.Verbose ? steps.Detail : null),
                    cancellationToken);
            }
            catch (InvalidOperationException ex)
            {
                failures[build] = ex.Message;
                context.Error.WriteLine(ex.Message);
            }
        }

        foreach ((TestBuild build, string application) in applications.ToArray())
        {
            if (context.Host.Components.MissingForTests(application) is { } missing)
            {
                applications.Remove(build);
                failures[build] = missing;
                context.Error.WriteLine(missing);
            }
            else if (await context.Options.RunSettings.FindAsync(build, application, steps) is { } settingsError)
            {
                applications.Remove(build);
                failures[build] = settingsError;
                context.Error.WriteLine(settingsError);
            }
        }
    }

    private static async Task<(int Code, SchedulerResult? Testing)> TestAsync(
        Context context,
        List<Target> targets,
        Target[] mutated,
        IReadOnlyList<TestBuild> testBuilds,
        Dictionary<TestBuild, string> applications,
        Dictionary<TestBuild, string> failures,
        ArchitectureTestSelection architecture,
        string cachePath,
        CancellationToken cancellationToken)
    {
        CommandLine commandLine = context.CommandLine;
        SchedulerOptions baseOptions = context.Options.Scheduler;
        StepReporter steps = context.Steps;
        Mutant[] mutants = [.. mutated.SelectMany(t => t.Result!.Mutants)];
        int mutantCount = mutated.Max(t => t.Result!.LastMutantId);
        LoopGuards? guards = context.Options.Guards ? new LoopGuards(mutantCount) : null;

        // Which project each mutant id belongs to.
        Dictionary<int, int> projectOf = mutated.SelectMany((t, index) => t.Result!.Mutants.Select(m => (m.Id, index))).ToDictionary(p => p.Id, p => p.index);

        // One runner per test project, over a sandbox with every mutated assembly its output holds.
        TestSandbox.TryDeleteDirectory(Path.Combine(context.Options.OutputDirectory, "work"));
        TestFilter? commandLineFilter = context.Options.TestFilter;
        RunSettingsSelection runSettings = context.Options.RunSettings;
        VerdictInputs? inputs = commandLine.Has("--no-result-cache")
            ? null
            : new VerdictInputs(context.Directory, VerdictInputs.OwnFiles(context.Options.OutputDirectory, CliApp.ResolveIncrementalFile(commandLine, context.Config, context.BaseDirectory, context.Host), context.BaseDirectory, [commandLine.Value("--config")]));
        IReadOnlyDictionary<int, string> mutantFiles = VerdictInputs.FilesOf(mutated.Select(t => t.Result!));
        context.Options.Memory.Limited = CliApp.LittleMemoryPrinter(context.Steps);
        var runners = new List<IsolatedRunner>();
        var reaches = new List<HashSet<int>>();
        foreach (TestBuild test in testBuilds)
        {
            if (!applications.TryGetValue(test, out string? application))
            {
                continue;
            }

            string outputFolder = Path.GetDirectoryName(application)!;
            // Projects of different folders can make assemblies of one name: the one that is there is then the referenced project's.
            HashSet<string> referenced = new(targets.Where(t => t.Tests.Contains(test)).Select(t => t.AssemblyName), StringComparer.OrdinalIgnoreCase);
            var reached = new HashSet<int>(Enumerable.Range(0, mutated.Length).Where(i =>
                File.Exists(Path.Combine(outputFolder, mutated[i].AssemblyName))
                && (mutated[i].Tests.Contains(test)
                    || (!referenced.Contains(mutated[i].AssemblyName)
                        && (mutated[i].Framework is not { } framework || framework.Equals(TargetFramework.OfAssembly(Path.Combine(outputFolder, mutated[i].AssemblyName))))))));
            if (reached.Count == 0)
            {
                continue;
            }

            RunSettings? settings = runSettings.For(application);
            Task<ITestDependencies?>? dependencies = inputs?.OfApplication(application);
            TestFilter? testFilter = runSettings.Filter(commandLineFilter, application);
            string[] assemblies = [.. reached.Select(i => mutated[i].Result!.ArtifactPath!)];
            steps.Detail($"test project: {test.Project}{(test.Framework is null ? "" : $" for {test.Framework}")} ({string.Join(", ", reached.Select(i => mutated[i].Name))})");
            runners.Add(new IsolatedRunner(test, context.Host.DotnetRunner(new MtpTestRunnerOptions
            {
                TestApplicationPath = application,
                MutatedAssemblyPaths = assemblies,
                MutantCount = mutantCount,
                WorkingDirectory = Path.Combine(context.Options.OutputDirectory, "work", runners.Count.ToString(CultureInfo.InvariantCulture)),
                Concurrency = baseOptions.Concurrency,
                MaxConcurrency = baseOptions.MaxConcurrency,
                Dependencies = dependencies,
                MutantFiles = mutantFiles,
                KeepWorkingDirectory = commandLine.Has("--keep-work"),
                TestFilter = testFilter,
                RunSettings = settings,
                PropertySeed = context.Options.PropertySeed,
                HitCountsVary = mutated.Any(t => t.ThreadedTests || t.BrowserTests),
                Precompiler = context.Options.Precompiler,
                Guards = guards,
                Memory = context.Options.Memory,
                PlaywrightTimeout = context.Options.PlaywrightTimeout,
                PlaywrightTimeoutSet = CliApp.PlaywrightTimeoutPrinter(steps, application, context.Options.PlaywrightTimeout),
                PropertyInputsFixed = CliApp.PropertyInputsPrinter(steps, application, context.Options.PropertySeed),
                LeaveOut = architecture.For(application),
                CoverageProgress = CliApp.CoverageProgressPrinter(steps, testFilter is null ? null : RunSettingsSelection.DescribeFilter(commandLineFilter, settings, withExpression: false), context.Host.Time),
                Timings = baseOptions.Timings,
            })));
            reaches.Add(reached);
            if (architecture.RunnerFor(application, [.. mutated.Select(t => t.Result!)], Path.Combine(context.Options.OutputDirectory, "work", runners.Count.ToString(CultureInfo.InvariantCulture)), baseOptions, commandLine.Has("--keep-work"), testFilter, dependencies, settings, context.Host) is { } architectureRunner)
            {
                runners.Add(new IsolatedRunner(test, architectureRunner));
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
                changed = await GitChanges.SinceAsync(context.Directory, since, cancellationToken, steps.Line);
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
                cache = await ResultCache.LoadAsync(incrementalPath, cancellationToken);
                steps.Line($"Incremental file: {context.Host.RelativeToCurrent(incrementalPath)} has {cache.Count} verdicts");
            }
            else
            {
                cache = await ResultCache.LoadAsync(cachePath, cancellationToken);
                if (incrementalPath is not null)
                {
                    steps.Line($"Incremental file: {context.Host.RelativeToCurrent(incrementalPath)} not found; it is written at the end");
                }
            }
        }

        Func<ResultCache, CancellationToken, Task> Save(IReadOnlyCollection<Mutant> judged) => async (verdicts, token) =>
        {
            await verdicts.SaveAsync(cachePath, judged, token);
            if (incrementalPath is not null)
            {
                await verdicts.SaveAsync(incrementalPath, judged, token);
            }
        };

        SchedulerOptions options = context.Options.ForRun(
            mutated.Any(t => t.ThreadedTests), cache, inScope, since, context.Run.Completion, browserTests: mutated.Any(t => t.BrowserTests), checkpoint: CliApp.Checkpoint(mutants, Save));

        int pending = mutants.Count(m => m.Status == MutantStatus.Pending);
        int lastShown = 0;
        steps.Live?.Mutants(mutants);
        Action<SchedulerProgress> afterwards = CliApp.AfterwardsPrinter(steps, TimeProvider.System);
        var progress = new CliApp.SyncProgress<SchedulerProgress>(p =>
        {
            steps.Live?.Report(p);
            if (p.Auditing)
            {
                steps.Line(CliApp.AuditStarts);
                return;
            }

            if (p.Pausing is { } pausing)
            {
                if (p.Last is null)
                {
                    steps.Line(CliApp.PausedLookStarts(pausing));
                }

                return;
            }

            if (p.SecondLook is not null || p.InDoubt is not null)
            {
                afterwards(p);
                return;
            }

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
            await using CancellationTokenRegistration stopping = CliApp.SayWhenStopping(steps, cancellationToken);
            try
            {
                testing = await steps.StepAsync(
                    $"mutate.net {CliApp.Version}: testing {pending} mutants of {mutated.Select(t => t.Path).Distinct().Count()} project(s) with {runners.Select(r => r.Test.Project).Distinct(StringComparer.OrdinalIgnoreCase).Count()} test project(s), {options.Concurrency} host(s) at once",
                    () => MutantScheduler.RunAsync(mutants, runner, options, progress, cancellationToken),
                    cancellationToken);
            }
            catch (Exception ex) when (ex is HostFailedException or NotEnoughMemoryException)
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
            failures[failed.Test] = failed.Failure!;
        }

        if (cache is not null)
        {
            // Also when the run is asked to stop only now: the verdicts are there.
            await Save(mutants)(cache, CancellationToken.None);
            if (incrementalPath is not null)
            {
                context.Output.WriteLine($"Incremental file: wrote {context.Host.RelativeToCurrent(incrementalPath)}: {testing.Reused} verdicts reused, {testing.Tested} tested");
            }
        }

        return (CliApp.Success, testing);
    }

    /// <summary>
    /// The project once for each framework that its tests load, each with the tests that load it; most have only one. A mutant
    /// placed in one build says nothing about the others, whose code can differ.
    /// </summary>
    private static List<Target> ForFrameworks(Target target, IReadOnlyList<TestBuild> builds, Dictionary<TestBuild, string> applications)
    {
        TestBuild[] tests = [.. builds.Where(b => target.TestProjects.Contains(b.Project, StringComparer.OrdinalIgnoreCase))];
        TestBuild[] built = [.. tests.Where(applications.ContainsKey)];
        IReadOnlyList<IGrouping<TargetFramework?, TestBuild>> groups = FrameworkRun.ByFramework(built, t => applications[t], target.Path);
        if (groups.Count < 2)
        {
            target.Tests.AddRange(tests);
            return [target];
        }

        var targets = new List<Target>();
        foreach (IGrouping<TargetFramework?, TestBuild> group in groups)
        {
            var one = new Target(target.Path, $"{target.Folder}-{group.Key}") { Name = $"{target.Name} ({group.Key})", Framework = group.Key };
            one.TestProjects.AddRange(group.Select(t => t.Project).Distinct(StringComparer.OrdinalIgnoreCase));
            one.Tests.AddRange(group);
            targets.Add(one);
        }

        // Tests that did not build cost the project, whichever framework they were for.
        targets[0].Tests.AddRange(tests.Except(built));
        return targets;
    }

    /// <summary>The project's result for the report: its own, or those of its frameworks together.</summary>
    private static MutationBuildResult Final(Target[] targets)
    {
        MutationBuildResult[] results = [.. targets.Select(Final)];
        return results.Length == 1 ? results[0] : new MutationBuildResult
        {
            ProjectName = targets.Select(t => t.Result?.ProjectName).FirstOrDefault(n => n is not null) ?? Path.GetFileNameWithoutExtension(targets[0].Path),
            ProjectPath = results[0].ProjectPath,
            Language = results[0].Language,
            Mutants = FrameworkRun.Merge([.. results.Select(r => r.Mutants)]),
            EquivalentMutants = [.. results.SelectMany(r => r.EquivalentMutants).Distinct()],
            ArtifactPath = results.Select(r => r.ArtifactPath).FirstOrDefault(p => p is not null),
            Errors = [.. targets.SelectMany(t => t.Errors.Select(e => $"{t.Framework}: {e}"))],
            Timings = Together(results),
        };
    }

    private static PhaseTimings Together(MutationBuildResult[] results)
    {
        var timings = new PhaseTimings();
        foreach (PhaseSample phase in results.SelectMany(r => r.Timings.Samples))
        {
            timings.Add(phase.Name, phase.Duration, phase.Use);
        }

        return timings;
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
        }
        : new MutationBuildResult
        {
            ProjectName = target.Name,
            ProjectPath = target.Path,
            Language = target.FSharp ? "fsharp" : "csharp",
            Mutants = [],
            Errors = target.Errors,
            Timings = new PhaseTimings(),
        };

    /// <summary>A line per project of a report: its mutants and score.</summary>
    internal static string ProjectTable(MutationReport report)
    {
        var text = new StringBuilder();
        int width = Math.Max(8, report.Projects.Max(p => p.Name.Length));
        foreach (ReportProject project in report.Projects)
        {
            MutationScore own = MutationScore.From(project.Files.SelectMany(f => f.Mutants), report.Score.ScoringRule);
            string state = project.Errors.Count > 0 ? "  FAILED" : "";
            text.AppendLine(CultureInfo.InvariantCulture, $"  {project.Name.PadRight(width)}  {own.Total,5} mutants  {own.Killed,5} killed  {own.Stopped,5} stopped  {own.Survived,5} survived  score {CliApp.Percent(own.Score),6}{state}");
        }

        return text.ToString();
    }

    private static void WriteSummary(Context context, List<Target> targets, MutationReport report, IReadOnlyList<string> reportPaths, SchedulerResult? testing)
    {
        var text = new StringBuilder();
        MutationScore score = report.Score;
        text.AppendLine(CultureInfo.InvariantCulture, $"{(context.Solution is null ? "Projects  " : $"Solution  {context.Name}, ")}{report.Projects.Count}{(context.Solution is null ? "" : " project(s)")}");
        text.Append(ProjectTable(report));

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
            text.Append(CliApp.CoverageLine(report.Coverage));
            text.AppendLine(CultureInfo.InvariantCulture, $"Tests     {testing.Tests}, {testing.Tested} mutants tested, {testing.Reused} reused from earlier runs{(testing.OutOfScope > 0 ? $", {testing.OutOfScope} unchanged and skipped" : "")}");
            if (CliApp.IncompleteLine(testing) is { } incomplete)
            {
                text.AppendLine(incomplete);
            }

            if (ReportFormats.StaticLine(report.Projects.SelectMany(p => p.Files.SelectMany(f => f.Mutants))) is { } statics)
            {
                text.AppendLine(CultureInfo.InvariantCulture, $"Static    {statics}");
            }

            text.Append(CliApp.SecondLookLine(testing));
            if (CliApp.ConfirmLine(testing) is { } confirm)
            {
                text.AppendLine(CultureInfo.InvariantCulture, $"Confirmed {confirm}");
            }

            text.Append(CliApp.AuditLines(testing));

            var survivors = report.Projects
                .SelectMany(p => p.Files.SelectMany(f => f.Mutants.Where(RunRecord.IsShown).Select(m => (Project: p.Name, File: f.Path, Mutant: m))))
                .OrderByDescending(s => s.Mutant.Severity == SurvivorSeverity.Error)
                .ToList();
            if (survivors.Count > 0)
            {
                text.AppendLine();
                text.AppendLine("Survived:");
                foreach (var (project, file, mutant) in survivors.Take(20))
                {
                    text.AppendLine(CultureInfo.InvariantCulture, $"  {project}/{file}:{mutant.Location.StartLine}  {mutant.OriginalText} -> {mutant.ReplacementText}  ({mutant.MutatorId}){ReportFormats.SeverityNote(mutant)}");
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
    internal sealed class IsolatedRunner(TestBuild test, ITestRunner inner) : ITestRunner
    {
        public TestBuild Test { get; } = test;

        public string? Failure { get; private set; }

        public async Task<CoverageResult> RunCoveragePassAsync(CancellationToken cancellationToken)
        {
            try
            {
                CoverageResult coverage = await inner.RunCoveragePassAsync(cancellationToken);
                TestCoverage[] failing = [.. coverage.Tests.Where(t => !t.Passed)];
                if (failing.Length == 0)
                {
                    return coverage;
                }

                var failed = new BaselineFailedException(failing);
                Failure = failed.Message + ". Fix the failing tests first: a mutant can only be judged against a passing test suite."
                    + (failed.Details is { } details ? Environment.NewLine + details : "");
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

        public Task<MutantRunResult> LookAgainAsync(int mutantId, IReadOnlyList<string> testIds, TimeSpan timeout, bool freshHost, int hitLimit, CancellationToken cancellationToken) =>
            inner.LookAgainAsync(mutantId, testIds, timeout, freshHost, hitLimit, cancellationToken);

        public bool CanPause => inner.CanPause;

        public Task<MutantRunResult> RunWithPausesAsync(int mutantId, IReadOnlyList<string> testIds, TimeSpan timeout, int hitLimit, bool original, CancellationToken cancellationToken) =>
            inner.RunWithPausesAsync(mutantId, testIds, timeout, hitLimit, original, cancellationToken);

        public Task<StagedRunResult> RunMutantInStagesAsync(int mutantId, IReadOnlyList<TestStage> stages, int hitLimit, CancellationToken cancellationToken) =>
            inner.RunMutantInStagesAsync(mutantId, stages, hitLimit, cancellationToken);

        public Task<IReadOnlyDictionary<int, IReadOnlySet<string>>> FindTestsInNewProcessAsync(IReadOnlyCollection<int> mutantIds, CancellationToken cancellationToken) =>
            inner.FindTestsInNewProcessAsync(mutantIds, cancellationToken);

        // A runner whose coverage pass failed ran no mutant, so it has no verdict to doubt.
        public Task<IReadOnlyCollection<int>> FindDoubtfulVerdictsAsync(CancellationToken cancellationToken) =>
            Failure is null ? inner.FindDoubtfulVerdictsAsync(cancellationToken) : Task.FromResult<IReadOnlyCollection<int>>([]);

        public IReadOnlyCollection<int> UncheckedVerdicts => inner.UncheckedVerdicts;

        public ValueTask DisposeAsync() => inner.DisposeAsync();
    }
}
