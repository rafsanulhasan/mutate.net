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

        List<Part> parts = Parts(selection);
        string[] languages = [.. parts.Select(p => p.Component).Concat(parts.Any(p => p.Component == "csharp") ? ["fsharp"] : []).Distinct()];
        run.Kind = "projects";
        run.Targets = [.. parts.SelectMany(p => p.Files)];
        run.Thresholds = options.Thresholds;
        run.Live = await CliApp.StartLiveAsync(options.Live, commandLine, request.Config, request.BaseDirectory, request.StartedAt, error, host, cancellationToken).ConfigureAwait(false);

        var reports = new List<MutationReport>();
        var results = new List<SchedulerResult>();
        var readers = new Dictionary<string, Func<ReportProject, string, string?>>(StringComparer.Ordinal);
        var codes = new List<int>();
        int? mutantsLeft = options.Scheduler.MaxMutants;
        TimeSpan? timeLeft = options.Scheduler.TimeBudget;
        int highestId = 0;
        for (int i = 0; i < parts.Count; i++)
        {
            Part part = parts[i];
            string files = string.Join(", ", part.Files.Select(host.RelativeToCurrent));
            output.WriteLine($"mutate.net {CliApp.Version}: {i + 1} of {parts.Count}: {files}");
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
            if (Least(own.Scheduler.MaxMutants, mutantsLeft) is { } mostMutants)
            {
                ownLine = ownLine.With("--max-mutants", mostMutants.ToString(CultureInfo.InvariantCulture));
            }

            if (Least(own.Scheduler.TimeBudget, timeLeft) is { } mostTime)
            {
                ownLine = ownLine.With("--time-budget", Math.Max(1, (long)Math.Ceiling(mostTime.TotalSeconds)).ToString(CultureInfo.InvariantCulture));
            }

            if (CliApp.ResolveIncrementalFile(ownLine, config, request.BaseDirectory, host) is { } incremental)
            {
                // A file keeps the verdicts of one run's mutants only.
                ownLine = ownLine.With("--incremental-file", Path.Combine(Path.GetDirectoryName(incremental)!, $"{Path.GetFileNameWithoutExtension(incremental)}.{part.Name}{Path.GetExtension(incremental)}"));
            }

            config.Reporters = [];
            var errors = new StringWriter(CultureInfo.InvariantCulture);
            var record = new RunRecord(output, host.Time)
            {
                Live = run.Live,
                FailOnSurvivors = config.FailOnSurvivors == true && !run.FailOnSurvivors,
            };
            run.Live?.NextPart(highestId);
            int code = await RunPartAsync(
                request with { CommandLine = ownLine, Config = config, Selection = part.Selection, Error = new TeeWriter(error, errors), Run = record },
                run.Live,
                cancellationToken).ConfigureAwait(false);
            codes.Add(code);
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

        MutationReport all = MutationReport.Combine(reports, request.StartedAt, host.Time.GetUtcNow(), options.Thresholds);
        string? Read(ReportProject project, string file) => readers[project.Path](project, file);
        run.Report = all;
        run.Testing = SchedulerResult.Combine(results);
        run.ReportPaths = await CliApp.WriteReportsAsync(all, options.Reporters, options.OutputDirectory, options.Thresholds, Read, host.Variable, cancellationToken).ConfigureAwait(false);
        WriteSummary(output, all, options.Thresholds, run, host.Time.GetElapsedTime(request.Start));
        await CliApp.PublishAsync(all, options.Reporters, commandLine, request.Config, request.BaseDirectory, Read, output, error, host, cancellationToken).ConfigureAwait(false);

        // A failure of any project first, then what the whole run says, then what a part's own thresholds say.
        if (codes.FirstOrDefault(c => c is CliApp.Failure or CliApp.UsageError) is not CliApp.Success and var failure)
        {
            error.WriteLine($"{all.Projects.Count(p => p.Errors.Count > 0)} of {all.Projects.Count} project(s) failed; the report has the others' results.");
            return failure;
        }

        int whole = run.ScoreExitCode(all, options.Thresholds, error);
        return whole != CliApp.Success ? whole : codes.FirstOrDefault(c => c != CliApp.Success);
    }

    private static async Task<int> RunPartAsync(CliApp.RunRequest request, LiveReporter? live, CancellationToken cancellationToken)
    {
        var steps = new StepReporter(request.Output, request.CommandLine.Has("--verbose"), request.Host.Time) { Live = live };
        try
        {
            return await CliApp.RunSelectionAsync(request, steps, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException && !DiskSpace.IsDiskFull(ex))
        {
            // Such as an engine that is not installed: the other projects can do without it.
            request.Error.WriteLine(ex.Message);
            return CliApp.Failure;
        }
    }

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
            parts.Add(new Part(Unique("dotnet"), component, new ProjectSelection(selection.Solution, selection.Dotnet, selection.TestProjects)));
        }

        parts.AddRange(selection.Others.Select(p => new Part(Unique(Path.GetFileName(Path.GetDirectoryName(p))!), InstalledComponents.ForProject(p), new ProjectSelection(null, [p], []))));
        return parts;
    }

    /// <summary>The report of a part that wrote none: its projects, with what it said went wrong.</summary>
    private static MutationReport Failed(CliApp.RunRequest request, Part part, string errors, MutationThresholds thresholds) =>
        MutationReport.Create(
            CliApp.Version,
            request.StartedAt,
            request.Host.Time.GetUtcNow(),
            [.. part.Files.Select(file => new MutationBuildResult
            {
                ProjectName = part.Component is "csharp" or "fsharp" ? Path.GetFileNameWithoutExtension(file) : Path.GetFileName(Path.GetDirectoryName(file))!,
                ProjectPath = file,
                Language = part.Component switch { "js" => "javascript", var other => other },
                Mutants = [],
                Errors = [errors.Trim() is { Length: > 0 } said ? said : "The run failed."],
                Timings = new PhaseTimings(),
            })],
            thresholds);

    private static void WriteSummary(TextWriter output, MutationReport report, MutationThresholds thresholds, RunRecord run, TimeSpan elapsed)
    {
        var text = new StringBuilder();
        text.AppendLine(CultureInfo.InvariantCulture, $"All projects  {report.Projects.Count}");
        if (report.Projects.Count > 0)
        {
            text.Append(SolutionRun.ProjectTable(report));
        }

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

    private static T? Least<T>(T? a, T? b) where T : struct, IComparable<T> =>
        a is { } x && b is { } y ? (x.CompareTo(y) <= 0 ? x : y) : a ?? b;

    /// <summary>Writes to two writers.</summary>
    internal sealed class TeeWriter(TextWriter first, TextWriter second) : TextWriter(CultureInfo.InvariantCulture)
    {
        public override Encoding Encoding => first.Encoding;

        public override void Write(char value)
        {
            first.Write(value);
            second.Write(value);
        }

        public override void Write(string? value)
        {
            first.Write(value);
            second.Write(value);
        }

        public override void WriteLine(string? value)
        {
            first.WriteLine(value);
            second.WriteLine(value);
        }
    }
}
