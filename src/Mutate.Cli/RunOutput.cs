using System.Globalization;
using System.Text;
using System.Text.Json;
using MutateNet.Core;

namespace MutateNet.Cli;

/// <summary>How a run prints its result: <c>text</c> for people, <c>json</c> (one summary object on stdout) for agents and CI.</summary>
internal enum OutputFormat
{
    /// <summary>Progress and the summary as text on stdout (the default).</summary>
    Text,

    /// <summary>Progress on stderr, and one compact JSON summary on stdout at the end.</summary>
    Json,
}

/// <summary>
/// What a run records for its end-of-run summary and exit code: the output format, the completion state, the
/// report and the files written. Filled in as the run goes, so even a run that fails early can be summarized.
/// </summary>
internal sealed class RunRecord(TextWriter stdout, TimeProvider? time = null) : IDisposable
{
    /// <summary>Most survivors listed in the JSON summary.</summary>
    public const int MaxSurvivors = 20;

    /// <summary>Compact JSON that keeps code readable (<c>a &lt; b</c>, not <c>a \u003C b</c>): it is printed, never embedded in HTML.</summary>
    internal static JsonWriterOptions JsonOptions { get; } = new() { Indented = false, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>The output format.</summary>
    public OutputFormat Format { get; set; }

    /// <summary>Where human progress lines go: stdout in text mode, stderr in JSON mode.</summary>
    public ForwardingWriter Human { get; } = new(stdout);

    /// <summary>Whether the run tested everything; anything may mark it incomplete.</summary>
    public RunCompletion Completion { get; } = new();

    /// <summary>Exit with <see cref="CliApp.SurvivorsFound"/> when any mutant survived.</summary>
    public bool FailOnSurvivors { get; set; }

    /// <summary><c>project</c>, <c>solution</c>, or <c>projects</c> for a list.</summary>
    public string Kind { get; set; } = "project";

    /// <summary>The project or solution file; null for a list, whose projects are <see cref="Targets"/>.</summary>
    public string? Target { get; set; }

    /// <summary>The files of a run over a list of projects.</summary>
    public IReadOnlyList<string> Targets { get; set; } = [];

    /// <summary>Reads the source of a file in the report, for the reports that show code.</summary>
    public Func<ReportProject, string, string?> ReadSource { get; set; } = CliApp.ReadSource;

    /// <summary>The report, once written.</summary>
    public MutationReport? Report { get; set; }

    /// <summary>The thresholds the run used.</summary>
    public MutationThresholds? Thresholds { get; set; }

    /// <summary>Report files written.</summary>
    public IReadOnlyList<string> ReportPaths { get; set; } = [];

    /// <summary>What the scheduler did, when tests ran.</summary>
    public SchedulerResult? Testing { get; set; }

    /// <summary>Shows the run on a dashboard while it goes on; null when that is off.</summary>
    public LiveReporter? Live { get; set; }

    /// <summary>True for one part of a run over projects of several languages.</summary>
    public bool IsPart { get; init; }

    /// <summary>Which <c>--mutate</c> patterns match a file.</summary>
    public MutatePatterns Patterns { get; } = new();

    private OutputLock? _lock;

    /// <summary>Takes the output folder until the run ends; false, with the reason on <paramref name="error"/>, when another run has it.</summary>
    public bool TryLock(string outputDirectory, TextWriter error)
    {
        if (_lock?.Directory == outputDirectory)
        {
            return true;
        }

        _lock?.Dispose();
        _lock = OutputLock.TryTake(outputDirectory);
        if (_lock is null)
        {
            error.WriteLine(OutputLock.InUse(outputDirectory));
        }

        return _lock is not null;
    }

    /// <summary>Gives the output folder back.</summary>
    public void Dispose()
    {
        _lock?.Dispose();
        _lock = null;
    }

    private readonly TimeProvider _time = time ?? TimeProvider.System;

    /// <summary>The run's start, as a timestamp of its clock.</summary>
    public long Start { get; } = (time ?? TimeProvider.System).GetTimestamp();

    /// <summary>Sets the format and points progress lines at stderr for JSON.</summary>
    public void UseFormat(OutputFormat format, TextWriter error)
    {
        Format = format;
        Human.Target = format == OutputFormat.Json ? error : stdout;
    }

    /// <summary>Parses <c>text</c> or <c>json</c>; null for anything else.</summary>
    public static OutputFormat? ParseFormat(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        null or "" or "text" => OutputFormat.Text,
        "json" => OutputFormat.Json,
        _ => null,
    };

    /// <summary>
    /// The exit code of a run that produced a report and no project failed: incomplete, then score below break,
    /// then survivors that <c>.editorconfig</c> makes an error, or any but the silent ones and the suggestions with --fail-on-survivors, else success. Says why on <paramref name="error"/>.
    /// </summary>
    public int ScoreExitCode(MutationReport report, MutationThresholds thresholds, TextWriter error)
    {
        if (!Completion.IsComplete)
        {
            error.WriteLine($"The run is incomplete ({string.Join("; ", Completion.Reasons)}). Exiting with code {CliApp.Incomplete}.");
            return CliApp.Incomplete;
        }

        if (thresholds.Breaks(report.Score.Score))
        {
            error.WriteLine(string.Create(CultureInfo.InvariantCulture, $"Mutation score {report.Score.Score:0.00}% is below the break threshold of {thresholds.Break}%{ReportFormats.UnconfirmedNote(report.Score)}. Exiting with code {CliApp.ScoreBelowBreak}."));
            return CliApp.ScoreBelowBreak;
        }

        Mutant[] survivors = [.. report.Projects.SelectMany(p => p.Files.SelectMany(f => f.Mutants)).Where(m => m.Status == MutantStatus.Survived)];
        if (survivors.Count(m => m.Severity == SurvivorSeverity.Error) is > 0 and var errors)
        {
            error.WriteLine($"{errors} mutant(s) survived that .editorconfig makes an error. Exiting with code {CliApp.SurvivorsFound}.");
            return CliApp.SurvivorsFound;
        }

        if (FailOnSurvivors && survivors.Count(m => m.Severity is not (SurvivorSeverity.Silent or SurvivorSeverity.Suggestion)) is > 0 and var survived)
        {
            error.WriteLine($"{survived} mutant(s) survived and --fail-on-survivors is set. Exiting with code {CliApp.SurvivorsFound}.");
            return CliApp.SurvivorsFound;
        }

        return CliApp.Success;
    }

    /// <summary>The name of an exit code, as the JSON summary's <c>result</c>.</summary>
    public static string ResultName(int exitCode) => exitCode switch
    {
        CliApp.Success => "passed",
        CliApp.Failure => "failed",
        CliApp.UsageError => "usage-error",
        CliApp.ScoreBelowBreak => "score-below-break",
        CliApp.Incomplete => "incomplete",
        CliApp.SurvivorsFound => "survivors",
        _ => "unknown",
    };

    /// <summary>The compact, one-line JSON summary of the run.</summary>
    public string ToJson(int exitCode)
    {
        using var stream = new MemoryStream();
        using (var json = new Utf8JsonWriter(stream, RunRecord.JsonOptions))
        {
            json.WriteStartObject();
            json.WriteString("tool", "mutate.net");
            json.WriteString("version", CliApp.Version);
            json.WriteNumber("exitCode", exitCode);
            json.WriteString("result", ResultName(exitCode));
            json.WriteBoolean("complete", Completion.IsComplete && exitCode != CliApp.Incomplete);
            json.WriteStartArray("incompleteReasons");
            foreach (string reason in Completion.Reasons)
            {
                json.WriteStringValue(reason);
            }

            json.WriteEndArray();
            json.WriteString("kind", Kind);
            if (Target is not null)
            {
                json.WriteString("target", Target);
            }

            if (Targets.Count > 0)
            {
                json.WriteStartArray("targets");
                foreach (string target in Targets)
                {
                    json.WriteStringValue(target);
                }

                json.WriteEndArray();
            }

            MutationScore? score = Report?.Score;
            WriteNumberOrNull(json, "score", score?.Score);
            WriteNumberOrNull(json, "scoringRule", score?.ScoringRule);
            WriteNumberOrNull(json, "coveredScore", score?.CoveredScore);
            if (Thresholds is { } thresholds)
            {
                json.WriteStartObject("thresholds");
                json.WriteNumber("high", thresholds.High);
                json.WriteNumber("low", thresholds.Low);
                json.WriteNumber("break", thresholds.Break);
                if (thresholds.Classify(score?.Score) is { } level)
                {
                    json.WriteString("level", level);
                }

                json.WriteBoolean("passed", !thresholds.Breaks(score?.Score));
                json.WriteEndObject();
            }
            else
            {
                json.WriteNull("thresholds");
            }

            if (score is { } s)
            {
                json.WriteStartObject("counts");
                json.WriteNumber("total", s.Total);
                foreach ((string name, int count) in ReportFormats.CountFields(s))
                {
                    json.WriteNumber(name, count);
                }

                json.WriteEndObject();
                json.WriteStartObject("notCounted");
                foreach ((string name, int count) in ReportFormats.NotCountedFields(s))
                {
                    json.WriteNumber(name, count);
                }

                json.WriteEndObject();
            }
            else
            {
                json.WriteNull("counts");
                json.WriteNull("notCounted");
            }

            if (Report?.Coverage is { Measured: true } coverage)
            {
                json.WriteStartObject("codeCoverage");
                WriteNumberOrNull(json, "lines", coverage.Lines?.Percent);
                WriteNumberOrNull(json, "branches", coverage.Branches?.Percent);
                WriteNumberOrNull(json, "methods", coverage.Methods?.Percent);
                json.WriteEndObject();
            }

            if (Testing is { } testing)
            {
                json.WriteNumber("tests", testing.Tests);
                json.WriteNumber("tested", testing.Tested);
                json.WriteNumber("reused", testing.Reused);
            }

            json.WriteNumber("durationMs", Math.Round(_time.GetElapsedTime(Start).TotalMilliseconds));
            json.WriteStartArray("reports");
            foreach (string path in ReportPaths)
            {
                json.WriteStringValue(path);
            }

            json.WriteEndArray();
            json.WriteStartArray("survivors");
            foreach (SurvivorRow row in Survivors(Report).Take(MaxSurvivors))
            {
                WriteSurvivor(json, row);
            }

            json.WriteEndArray();
            json.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    /// <summary>A surviving mutant with the project and file it is in.</summary>
    internal sealed record SurvivorRow(ReportProject Project, ReportFile File, Mutant Mutant);

    /// <summary>True for a survivor that is shown outside the report files too: <c>.editorconfig</c> does not make it silent.</summary>
    internal static bool IsShown(Mutant mutant) => mutant is { Status: MutantStatus.Survived, Severity: not SurvivorSeverity.Silent };

    /// <summary>The surviving mutants of a report that are not silent: errors first, then by project, file and line.</summary>
    internal static IEnumerable<SurvivorRow> Survivors(MutationReport? report) =>
        report is null ? [] : report.Projects
            .SelectMany(p => p.Files.SelectMany(f => f.Mutants.Where(IsShown).Select(m => new SurvivorRow(p, f, m))))
            .OrderByDescending(r => r.Mutant.Severity == SurvivorSeverity.Error)
            .ThenBy(r => r.Project.Name, StringComparer.Ordinal)
            .ThenBy(r => r.File.Path, StringComparer.Ordinal)
            .ThenBy(r => r.Mutant.Location.StartLine)
            .ThenBy(r => r.Mutant.Id);

    /// <summary>Writes one survivor as a JSON object.</summary>
    internal static void WriteSurvivor(Utf8JsonWriter json, SurvivorRow row)
    {
        json.WriteStartObject();
        json.WriteNumber("id", row.Mutant.Id);
        json.WriteString("project", row.Project.Name);
        json.WriteString("file", row.File.Path);
        json.WriteNumber("line", row.Mutant.Location.StartLine);
        json.WriteNumber("column", row.Mutant.Location.StartColumn);
        json.WriteString("mutator", row.Mutant.MutatorId);
        if (row.Mutant.Severity is { } severity)
        {
            json.WriteString("severity", severity.ToString());
        }

        json.WriteString("original", row.Mutant.OriginalText);
        json.WriteString("replacement", row.Mutant.ReplacementText);
        json.WriteEndObject();
    }

    private static void WriteNumberOrNull(Utf8JsonWriter json, string name, double? value)
    {
        if (value is { } v)
        {
            json.WriteNumber(name, Math.Round(v, 2, MidpointRounding.AwayFromZero));
        }
        else
        {
            json.WriteNull(name);
        }
    }
}

/// <summary>A writer that forwards to another, which can be switched (stdout, or stderr when stdout carries JSON).</summary>
internal sealed class ForwardingWriter(TextWriter target) : TextWriter(CultureInfo.InvariantCulture)
{
    /// <summary>The writer text goes to.</summary>
    public TextWriter Target { get; set; } = target;

    /// <inheritdoc />
    public override Encoding Encoding => Target.Encoding;

    /// <inheritdoc />
    public override void Write(char value) => Target.Write(value);

    /// <inheritdoc />
    public override void Write(string? value) => Target.Write(value);

    /// <inheritdoc />
    public override void WriteLine() => Target.WriteLine();

    /// <inheritdoc />
    public override void WriteLine(string? value) => Target.WriteLine(value);

    /// <inheritdoc />
    public override void Flush() => Target.Flush();
}
