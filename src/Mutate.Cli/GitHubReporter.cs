using System.Globalization;
using System.Text;
using MutateNet.Core;

namespace MutateNet.Cli;

/// <summary>
/// The <c>github</c> reporter: a Markdown job summary (the score against the thresholds, every outcome, the top
/// survivors), appended to the file in <c>$GITHUB_STEP_SUMMARY</c> or written to the output folder, and, under
/// GitHub Actions, a <c>::warning</c> annotation per surviving mutant so they show on the pull request's diff.
/// </summary>
internal static class GitHubReporter
{
    /// <summary>The reporter's name in <c>--reporter</c>.</summary>
    public const string Name = "github";

    /// <summary>The summary's file name in the output folder, when <c>$GITHUB_STEP_SUMMARY</c> is not set.</summary>
    public const string FileName = "mutate-github-summary.md";

    /// <summary>Survivors listed in the summary's table.</summary>
    public const int MaxSummarySurvivors = 20;

    /// <summary>Most annotations written: GitHub shows only so many per step.</summary>
    public const int MaxAnnotations = 50;

    /// <summary>The job summary in Markdown, built on <see cref="ReportFormats.Markdown"/>.</summary>
    public static string Summary(MutationReport report, MutationThresholds thresholds)
    {
        ArgumentNullException.ThrowIfNull(report);
        var text = new StringBuilder(ReportFormats.Markdown(report, MaxSummarySurvivors, thresholds));
        if (report.Projects.Count > 1)
        {
            text.AppendLine();
            text.AppendLine("| Project | Mutants | Killed | Survived | Score | Timeouts | Hit limits | Compile errors |");
            text.AppendLine("| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |");
            foreach (ReportProject project in report.Projects)
            {
                MutationScore own = MutationScore.From(project.Files.SelectMany(f => f.Mutants));
                text.AppendLine(CultureInfo.InvariantCulture, $"| {project.Name}{(project.Errors.Count > 0 ? " (failed)" : "")} | {own.Total} | {own.Killed} | {own.Survived} | {CliApp.Percent(own.Score)} | {own.Timeout} | {own.HitLimit} | {own.CompileError} |");
            }
        }

        text.AppendLine();
        return text.ToString();
    }

    /// <summary>
    /// Writes the summary: appended to <c>$GITHUB_STEP_SUMMARY</c> when set, else to <see cref="FileName"/> in
    /// <paramref name="outputDirectory"/>. Returns the file written.
    /// </summary>
    public static async Task<string> WriteSummaryAsync(MutationReport report, MutationThresholds thresholds, string outputDirectory, Func<string, string?> environment, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(environment);
        string summary = Summary(report, thresholds);
        if (environment("GITHUB_STEP_SUMMARY") is { Length: > 0 } stepSummary)
        {
            await File.AppendAllTextAsync(stepSummary, summary, cancellationToken).ConfigureAwait(false);
            return stepSummary;
        }

        string path = Path.Combine(outputDirectory, FileName);
        await File.WriteAllTextAsync(path, summary, cancellationToken).ConfigureAwait(false);
        return path;
    }

    /// <summary>
    /// Writes a <c>::warning</c> workflow command per survivor (at most <see cref="MaxAnnotations"/>) when
    /// <c>GITHUB_ACTIONS</c> is <c>true</c>. File paths are relative to <c>$GITHUB_WORKSPACE</c> (else the current
    /// folder), as GitHub expects. Returns how many were written.
    /// </summary>
    public static int WriteAnnotations(MutationReport report, TextWriter output, Func<string, string?> environment, string currentDirectory)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(environment);
        if (!string.Equals(environment("GITHUB_ACTIONS"), "true", StringComparison.OrdinalIgnoreCase))
        {
            return 0;
        }

        string root = environment("GITHUB_WORKSPACE") is { Length: > 0 } workspace ? workspace : currentDirectory;
        RunRecord.SurvivorRow[] survivors = [.. RunRecord.Survivors(report)];
        int written = 0;
        foreach (RunRecord.SurvivorRow row in survivors.Take(MaxAnnotations))
        {
            output.WriteLine(Annotation(row, root));
            written++;
        }

        if (survivors.Length > MaxAnnotations)
        {
            output.WriteLine($"::notice title=mutate.net::{survivors.Length - MaxAnnotations} more surviving mutants are not annotated; see the job summary or the report.");
        }

        return written;
    }

    /// <summary>One <c>::warning</c> line for a survivor.</summary>
    internal static string Annotation(RunRecord.SurvivorRow row, string root)
    {
        ArgumentNullException.ThrowIfNull(row);
        string projectDirectory = Path.GetDirectoryName(row.Project.Path) ?? "";
        string full = Path.GetFullPath(Path.Combine(projectDirectory, row.File.Path));
        string file = Path.GetRelativePath(root, full).Replace('\\', '/');
        Mutant mutant = row.Mutant;
        string message = $"Mutant {mutant.Id} survived: {OneLine(mutant.OriginalText)} -> {OneLine(mutant.ReplacementText)} ({mutant.MutatorId}). No test failed with this change.";
        return string.Create(CultureInfo.InvariantCulture,
            $"::warning file={Property(file)},line={mutant.Location.StartLine},col={mutant.Location.StartColumn},endLine={mutant.Location.EndLine},title={Property("Survived mutant: " + mutant.MutatorId)}::{Data(message)}");
    }

    private static string OneLine(string text)
    {
        string flat = string.Join(' ', text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).Select(l => l.Trim()));
        return flat.Length > 80 ? flat[..77] + "..." : flat;
    }

    // Escaping as in @actions/core: data escapes %, CR and LF; properties also : and ,.
    private static string Data(string value) =>
        value.Replace("%", "%25", StringComparison.Ordinal).Replace("\r", "%0D", StringComparison.Ordinal).Replace("\n", "%0A", StringComparison.Ordinal);

    private static string Property(string value) =>
        Data(value).Replace(":", "%3A", StringComparison.Ordinal).Replace(",", "%2C", StringComparison.Ordinal);
}
