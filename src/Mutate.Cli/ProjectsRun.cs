using System.Globalization;
using System.Text;
using MutateNet.Core;

namespace MutateNet.Cli;

/// <summary>
/// A run over projects of several languages: the C# and F# ones together, every other project on its own, one after
/// another, each into its own folder under <c>projects</c> in the output folder. One report, one score and one exit code
/// cover them all; a project that fails is recorded, and the others still run.
/// </summary>
internal static class ProjectsRun
{
    private sealed record Part(string Name, string Component, ProjectSelection Selection)
    {
        /// <summary>The files it runs.</summary>
        public IReadOnlyList<string> Files => Selection.Solution is { } solution ? [solution] : Selection.Projects;
    }

    public static async Task<int> RunAsync(CliApp.RunRequest request, ProjectSelection selection, CancellationToken cancellationToken)
    {
        CommandLine commandLine = request.CommandLine;
        CliHost host = request.Host;
        RunRecord run = request.Run;
        TextWriter output = request.Output;
        TextWriter error = request.Error;
        if (CliApp.ParseRunOptions(commandLine, request.Config, request.BaseDirectory, out string? optionsError, host: host) is not { } options)
        {
            error.WriteLine(optionsError);
            return CliApp.UsageError;
        }

        if (!run.TryLock(options.OutputDirectory, error))
        {
            return CliApp.Failure;
        }

        List<Part> parts = Parts(selection);
        IReadOnlyCollection<string> languages = Languages(selection);
        run.Kind = "projects";
        run.Targets = [.. parts.SelectMany(p => p.Files)];
        run.Thresholds = options.Thresholds;
        run.Live = await CliApp.StartLiveAsync(options.Live, commandLine, request.Config, request.BaseDirectory, request.StartedAt, error, host, cancellationToken);

        var reports = new List<MutationReport>();
        var results = new List<SchedulerResult>();
        var readers = new Dictionary<string, Func<ReportProject, string, string?>>(StringComparer.Ordinal);
        var codes = new List<int>();
        int? mutantsLeft = options.Scheduler.MaxMutants;
        TimeSpan? timeLeft = options.Scheduler.TimeBudget;
        int highestId = 0;
        bool stopped = false;
        for (int i = 0; i < parts.Count; i++)
        {
            Part part = parts[i];
            string files = string.Join(", ", part.Files.Select(host.RelativeToCurrent));
            output.WriteLine($"mutate.net {CliApp.Version}: {i + 1} of {parts.Count}: {files}");
            if (stopped)
            {
                string reason = $"Stopped before {files}.";
                output.WriteLine($"  not run: {reason}");
                run.Completion.MarkIncomplete(reason);
                continue;
            }

            if (mutantsLeft <= 0 || timeLeft <= TimeSpan.Zero)
            {
                string reason = $"The budget ran out before {files}.";
                output.WriteLine($"  not run: {reason}");
                run.Completion.MarkIncomplete(reason);
                continue;
            }

            (CommandLine ownLine, MutateConfig config) = LanguageGlobs.For(part.Component, languages, commandLine, request.ConfigFor(part.Component));
            if (CliApp.ParseRunOptions(ownLine, config, request.BaseDirectory, out optionsError, host: host) is not { } own)
            {
                error.WriteLine(optionsError);
                return CliApp.UsageError;
            }

            // The part writes its JSON report beside its other files; the run's reporters get the one report of all.
            // Thresholds that are the whole run's judge the whole; those of a language of its own judge its part.
            string folder = Path.Combine(options.OutputDirectory, "projects", part.Name);
            ownLine = ownLine
                .With("--output", folder)
                .With("--reporter", "json")
                .With("--break-at", (own.Thresholds.Break == options.Thresholds.Break ? 0 : own.Thresholds.Break).ToString(CultureInfo.InvariantCulture));
            if (((int?[])[own.Scheduler.MaxMutants, mutantsLeft]).Min() is { } mostMutants)
            {
                ownLine = ownLine.With("--max-mutants", mostMutants.ToString(CultureInfo.InvariantCulture));
            }

            if (((TimeSpan?[])[own.Scheduler.TimeBudget, timeLeft]).Min() is { } mostTime)
            {
                ownLine = ownLine.With("--time-budget", ((long)Math.Ceiling(mostTime.TotalSeconds)).ToString(CultureInfo.InvariantCulture));
            }

            if (CliApp.ResolveIncrementalFile(ownLine, config, request.BaseDirectory, host) is { } incremental)
            {
                // A file keeps the verdicts of one run's mutants only.
                ownLine = ownLine.With("--incremental-file", Path.Combine(Path.GetDirectoryName(incremental)!, $"{Path.GetFileNameWithoutExtension(incremental)}.{part.Name}{Path.GetExtension(incremental)}"));
            }

            var errors = new KeptWriter(error);
            using var record = new RunRecord(output, host.Time)
            {
                IsPart = true,
                Live = run.Live,
                FailOnSurvivors = config.FailOnSurvivors == true && !run.FailOnSurvivors,
            };
            run.Live?.NextPart(highestId);
            int code;
            try
            {
                code = await RunPartAsync(
                    request with { CommandLine = ownLine, Config = config, Selection = part.Selection, Error = errors, Run = record },
                    cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested && reports.Count > 0)
            {
                // Before it had a verdict; the projects before it have theirs.
                stopped = true;
                run.Completion.MarkIncomplete($"Stopped during {files}.");
                continue;
            }

            stopped = cancellationToken.IsCancellationRequested;
            codes.Add(code);
            run.Patterns.Add(record.Patterns);
            foreach (string reason in record.Completion.Reasons)
            {
                run.Completion.MarkIncomplete(reason);
            }

            MutationReport report = record.Report ?? Failed(request, part, errors.ToString(), options.Thresholds);
            reports.Add(report);
            highestId += report.HighestId;
            foreach (ReportProject project in report.Projects)
            {
                readers[project.Path] = record.ReadSource;
            }

            if (record.Testing is { } testing)
            {
                results.Add(testing);
                mutantsLeft -= testing.Tested;
                timeLeft -= testing.MutantTime;
            }

            output.WriteLine();
        }

        // A part that failed or did not run had no look at its files.
        if (codes.Count == parts.Count && !codes.Any(c => c is CliApp.Failure or CliApp.UsageError) && !stopped && !CliApp.CheckPatterns(run, error))
        {
            return CliApp.UsageError;
        }

        MutationReport all = MutationReport.Combine(reports, request.StartedAt, host.Time.GetUtcNow(), options.Thresholds);
        string? Read(ReportProject project, string file) => readers[project.Path](project, file);
        run.Report = all;
        run.Testing = SchedulerResult.Combine(results);
        run.ReportPaths = await CliApp.WriteReportsAsync(all, options.Reporters, options.OutputDirectory, options.Thresholds, Read, host.Variable, CancellationToken.None);
        WriteSummary(output, all, options.Thresholds, run, host.Time.GetElapsedTime(request.Start));
        if (!stopped)
        {
            await CliApp.PublishAsync(all, options.Reporters, commandLine, request.Config, request.BaseDirectory, Read, output, error, host, cancellationToken);
        }

        // A failure of any project first, then what the whole run says, then what a part's own thresholds say.
        if (codes.FirstOrDefault(c => c is CliApp.Failure or CliApp.UsageError) is not CliApp.Success and var failure)
        {
            error.WriteLine($"{all.Projects.Count(p => p.Errors.Count > 0)} of {all.Projects.Count} project(s) failed; the report has the others' results.");
            return failure;
        }

        int whole = run.ScoreExitCode(all, options.Thresholds, error);
        return whole != CliApp.Success ? whole : codes.FirstOrDefault(c => c != CliApp.Success);
    }

    private static async Task<int> RunPartAsync(CliApp.RunRequest request, CancellationToken cancellationToken)
    {
        var steps = new StepReporter(request.Output, request.CommandLine.Has("--verbose"), request.Host.Time);
        try
        {
            return await CliApp.RunSelectionAsync(request, steps, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException && !DiskSpace.IsDiskFull(ex))
        {
            // Such as an engine that is not installed: the other projects can do without it.
            request.Error.WriteLine(ex.Message);
            return CliApp.Failure;
        }
    }

    /// <summary>The components of the run's languages; a solution with C# projects can have F# projects too.</summary>
    internal static IReadOnlyCollection<string> Languages(ProjectSelection selection) =>
        selection.Components.Contains("csharp") ? [.. selection.Components, "fsharp"] : [.. selection.Components];

    private static List<Part> Parts(ProjectSelection selection)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string Unique(string name)
        {
            string unique = name;
            for (int n = 2; !names.Add(unique); n++)
            {
                unique = string.Create(CultureInfo.InvariantCulture, $"{name}-{n}");
            }

            return unique;
        }

        var parts = new List<Part>();
        if (selection.Solution is not null || selection.Dotnet.Count > 0)
        {
            string component = selection.Solution is null && selection.Dotnet.All(p => InstalledComponents.ForProject(p) == "fsharp") ? "fsharp" : "csharp";
            parts.Add(new Part(Unique("dotnet"), component, selection with { Projects = selection.Dotnet }));
        }

        parts.AddRange(selection.Others.Select(p => new Part(Unique(Path.GetFileName(Path.GetDirectoryName(p))!), InstalledComponents.ForProject(p), selection with { Solution = null, Projects = [p] })));
        return parts;
    }

    /// <summary>The report of a part that wrote none: its projects, with what it said went wrong. The report of all has the times.</summary>
    private static MutationReport Failed(CliApp.RunRequest request, Part part, string errors, MutationThresholds thresholds) =>
        MutationReport.Create(
            CliApp.Version,
            request.StartedAt,
            request.StartedAt,
            [.. part.Files.Select(file => new MutationBuildResult
            {
                ProjectName = part.Component is "csharp" or "fsharp" ? Path.GetFileNameWithoutExtension(file) : Path.GetFileName(Path.GetDirectoryName(file))!,
                ProjectPath = file,
                Language = InstalledComponents.ForProject(file) switch { "js" => "javascript", var other => other },
                Mutants = [],
                Errors = [errors.Trim()],
                Timings = new PhaseTimings(),
            })],
            thresholds);

    private static void WriteSummary(TextWriter output, MutationReport report, MutationThresholds thresholds, RunRecord run, TimeSpan elapsed)
    {
        var text = new StringBuilder();
        text.AppendLine(CultureInfo.InvariantCulture, $"All projects  {report.Projects.Count}");
        text.Append(SolutionRun.ProjectTable(report));
        if (run.Testing is { } testing)
        {
            text.AppendLine(CultureInfo.InvariantCulture, $"Tests     {testing.Tests}, {testing.Tested} mutants tested, {testing.Reused} reused from earlier runs");
        }

        text.AppendLine(CliApp.TimingLine("total", elapsed, null));
        foreach (string path in run.ReportPaths)
        {
            text.AppendLine(CultureInfo.InvariantCulture, $"Report            {path}");
        }

        text.AppendLine();
        text.Append(CliApp.ScoreLines(report.Score, thresholds));
        text.Append(CliApp.CoverageLine(report.Coverage));
        output.Write(text.ToString());
    }

    /// <summary>Passes on what is written, and keeps it.</summary>
    internal sealed class KeptWriter(TextWriter next) : StringWriter(CultureInfo.InvariantCulture)
    {
        public override Encoding Encoding => next.Encoding;

        public override void Write(char value)
        {
            next.Write(value);
            base.Write(value);
        }

        public override void Write(string? value)
        {
            next.Write(value);
            base.Write(value);
        }
    }
}
