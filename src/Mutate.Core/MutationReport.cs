using System.Text.Json;
using System.Text.Json.Serialization;

namespace MutateNet.Core;

/// <summary>The native mutate.net report (schema version 1). JSON is the source of truth for every other reporter.</summary>
public sealed class MutationReport
{
    /// <summary>The report schema version.</summary>
    public int SchemaVersion { get; init; } = 1;

    /// <summary>The tool that wrote the report.</summary>
    public required string ToolVersion { get; init; }

    /// <summary>When the run started.</summary>
    public required DateTimeOffset StartedAt { get; init; }

    /// <summary>When the run ended.</summary>
    public required DateTimeOffset EndedAt { get; init; }

    /// <summary>Phase durations in milliseconds, in the order they ran.</summary>
    public required IReadOnlyList<ReportPhase> Phases { get; init; }

    /// <summary>One entry per mutated project.</summary>
    public required IReadOnlyList<ReportProject> Projects { get; init; }

    /// <summary>Counts and scores over every project.</summary>
    public required MutationScore Score { get; init; }

    /// <summary>Each outcome that counts as a percentage of the mutants, with the two scores. Null in reports from before 1.0.0-preview5.</summary>
    public ReportPercentages? Percentages { get; init; }

    /// <summary>The score thresholds the run used and how the score fared. Null in reports from before 1.0.0-preview5.</summary>
    public ReportThresholds? Thresholds { get; init; }

    /// <summary>
    /// True when a budget (<c>--max-mutants</c>, <c>--time-budget</c>) left mutants untested: they are
    /// <see cref="MutantStatus.Ignored"/> and out of the score, which covers only the mutants that were tested.
    /// </summary>
    public bool Incomplete { get; init; }

    /// <summary>Which budget cut the run short and how much it left; null for a complete run.</summary>
    public string? IncompleteReason { get; init; }

    /// <summary>How many mutants a budget left untested; null for a complete run.</summary>
    public int? Untested { get; init; }

    /// <summary>
    /// With <c>--confirm-kills</c>: the killing tests that failed on the original code too (flaky), by name. Null when
    /// kills were not confirmed. Confirmed kills are marked <c>"killConfirmed": true</c> on the mutant.
    /// </summary>
    public IReadOnlyList<string>? FlakyTests { get; init; }

    /// <summary>With <c>--audit</c>: the mutants that were tested again with every test in a fresh process, and what was found. Null without.</summary>
    public AuditReport? Audit { get; init; }

    /// <summary>
    /// How many mutants the equivalent-mutant filters dropped (not placed, not tested, not in the score). Each
    /// project lists them in <see cref="ReportProject.EquivalentMutants"/>. Null in reports from before 1.0.0-preview6.
    /// </summary>
    public int? EquivalentFiltered { get; init; }

    /// <summary>
    /// The line, branch and method coverage of the original code, over every project. Null when it was not measured, and in reports from
    /// before 1.0.0-preview8.
    /// </summary>
    public ReportCoverage? Coverage { get; init; }

    /// <summary>
    /// Builds a report from build results, recording <paramref name="thresholds"/> (default: high 80, low 60, break
    /// off) and, from <paramref name="testing"/>, whether a budget left the run incomplete.
    /// </summary>
    /// <param name="toolVersion">The tool's version.</param>
    /// <param name="startedAt">When the run started.</param>
    /// <param name="endedAt">When it ended.</param>
    /// <param name="results">The build result of each project.</param>
    /// <param name="thresholds">The score thresholds.</param>
    /// <param name="testing">What the test phase did, when tests ran.</param>
    /// <param name="timings">Where the run spent its time beyond the build phases; added to the phases as <c>run:</c> entries.</param>
    /// <param name="coverage">The code coverage of each project, by its path.</param>
    public static MutationReport Create(string toolVersion, DateTimeOffset startedAt, DateTimeOffset endedAt, IReadOnlyList<MutationBuildResult> results, MutationThresholds? thresholds = null, SchedulerResult? testing = null, RunTimings? timings = null, IReadOnlyDictionary<string, CodeCoverage>? coverage = null)
    {
        ArgumentNullException.ThrowIfNull(results);
        var projects = new List<ReportProject>(results.Count);
        var phases = new List<ReportPhase>();
        foreach (MutationBuildResult result in results)
        {
            var files = result.Mutants
                .GroupBy(m => m.FilePath, StringComparer.Ordinal)
                .OrderBy(g => g.Key, StringComparer.Ordinal)
                .Select(g => new ReportFile(g.Key, [.. g.OrderBy(m => m.Id)]))
                .ToList();
            projects.Add(new ReportProject(result.ProjectName, result.ProjectPath, result.Language, result.ArtifactPath, result.Errors, files)
            {
                EquivalentMutants = result.EquivalentMutants.Count > 0 ? result.EquivalentMutants : null,
                Coverage = coverage?.GetValueOrDefault(result.ProjectPath)?.ToReport(),
            });
            phases.AddRange(result.Timings.Samples.Select(p => new ReportPhase($"{result.ProjectName}:{p.Name}", p.Duration.TotalMilliseconds)
            {
                AllocatedBytes = p.Use?.AllocatedBytes,
                CpuMilliseconds = p.Use?.CpuTime.TotalMilliseconds,
            }));
        }

        if (timings is not null)
        {
            phases.AddRange(timings.Entries.Select(e => new ReportPhase("run:" + e.Name, e.Total.TotalMilliseconds) { Count = e.Count }));
        }

        MutationScore score = MutationScore.From(results.SelectMany(r => r.Mutants));
        return new MutationReport
        {
            ToolVersion = toolVersion,
            StartedAt = startedAt,
            EndedAt = endedAt,
            Phases = phases,
            Projects = projects,
            Score = score,
            EquivalentFiltered = results.Sum(r => r.EquivalentMutants.Count),
            Coverage = ReportCoverage.Sum(projects),
            Percentages = ReportPercentages.From(score),
            Thresholds = ReportThresholds.From(thresholds ?? MutationThresholds.Default, score.Score),
            Incomplete = testing?.Incomplete == true,
            IncompleteReason = testing?.Incomplete == true ? testing.IncompleteReason : null,
            Untested = testing?.Incomplete == true ? testing.Untested : null,
            FlakyTests = testing is { ConfirmedKills: > 0 } or { RetestedKills: > 0 } ? testing.FlakyTests : null,
            Audit = testing?.Audit,
        };
    }

    /// <summary>
    /// One report of several runs, in their order. Every run numbers its mutants from 1, so those of each next run move up
    /// by the highest id before them.
    /// </summary>
    /// <param name="reports">The reports, of at least one run.</param>
    /// <param name="startedAt">When the first run started.</param>
    /// <param name="endedAt">When the last one ended.</param>
    /// <param name="thresholds">The thresholds of the whole.</param>
    public static MutationReport Combine(IReadOnlyList<MutationReport> reports, DateTimeOffset startedAt, DateTimeOffset endedAt, MutationThresholds thresholds)
    {
        ArgumentNullException.ThrowIfNull(reports);
        var projects = new List<ReportProject>();
        int offset = 0;
        var audits = new List<(AuditReport?, int)>();
        foreach (MutationReport report in reports)
        {
            int add = offset;
            projects.AddRange(report.Projects.Select(p => p with
            {
                Files = [.. p.Files.Select(f => new ReportFile(f.Path, [.. f.Mutants.Select(m => add == 0 ? m : m.WithId(m.Id + add))]))],
            }));
            audits.Add((report.Audit, offset));
            offset += report.HighestId;
        }

        // What the runs measured under the same name adds up.
        ReportPhase[] all = [.. reports.SelectMany(r => r.Phases)];
        IEnumerable<ReportPhase> phases = all.Where(p => p.Count is null).Concat(all.Where(p => p.Count is not null)
            .GroupBy(p => p.Name, StringComparer.Ordinal)
            .Select(g => new ReportPhase(g.Key, g.Sum(p => p.Milliseconds)) { Count = g.Sum(p => p.Count) }));
        MutationScore score = MutationScore.From(projects.SelectMany(p => p.Files.SelectMany(f => f.Mutants)));
        string[] flaky = [.. reports.SelectMany(r => r.FlakyTests ?? []).Distinct(StringComparer.Ordinal)];
        return new MutationReport
        {
            ToolVersion = reports[0].ToolVersion,
            StartedAt = startedAt,
            EndedAt = endedAt,
            Phases = [.. phases],
            Projects = projects,
            Score = score,
            EquivalentFiltered = reports.Sum(r => r.EquivalentFiltered ?? 0),
            Coverage = ReportCoverage.Sum(projects),
            Percentages = ReportPercentages.From(score),
            Thresholds = ReportThresholds.From(thresholds, score.Score),
            Incomplete = reports.Any(r => r.Incomplete),
            IncompleteReason = reports.Any(r => r.Incomplete) ? string.Join(" ", reports.Select(r => r.IncompleteReason).OfType<string>().Distinct(StringComparer.Ordinal)) : null,
            Untested = reports.Any(r => r.Incomplete) ? reports.Sum(r => r.Untested ?? 0) : null,
            FlakyTests = reports.Any(r => r.FlakyTests is not null) ? flaky : null,
            Audit = AuditReport.Combine(audits),
        };
    }

    /// <summary>The highest mutant id in the report; 0 without mutants.</summary>
    [JsonIgnore]
    public int HighestId => Projects.SelectMany(p => p.Files.SelectMany(f => f.Mutants)).Select(m => m.Id).DefaultIfEmpty().Max();

    /// <summary>Writes the report as indented JSON.</summary>
    public Task WriteAsync(Stream stream, CancellationToken cancellationToken) =>
        JsonSerializer.SerializeAsync(stream, this, ReportJsonContext.Default.MutationReport, cancellationToken);

    /// <summary>Reads a report written by <see cref="WriteAsync"/>.</summary>
    public static async Task<MutationReport?> ReadAsync(Stream stream, CancellationToken cancellationToken) =>
        await JsonSerializer.DeserializeAsync(stream, ReportJsonContext.Default.MutationReport, cancellationToken).ConfigureAwait(false);
}

/// <summary>A timed phase.</summary>
public sealed record ReportPhase(string Name, double Milliseconds)
{
    /// <summary>Bytes the tool allocated during the phase, when measured.</summary>
    public long? AllocatedBytes { get; init; }

    /// <summary>CPU time the tool used during the phase, when measured (child processes not included).</summary>
    public double? CpuMilliseconds { get; init; }

    /// <summary>For a <c>run:</c> phase, how many times it happened (its milliseconds are the sum); otherwise null.</summary>
    public int? Count { get; init; }
}

/// <summary>
/// Each outcome that counts as a percentage of <see cref="MutationScore.Total"/> (they add up to 100), rounded to two
/// decimals, and the two scores: <see cref="MutationScore.Score"/> and <see cref="MutationScore.CoveredScore"/>.
/// Unconfirmed stops, compile errors, runtime errors and ignored mutants have only their counts, in the score. So do timeouts and hit
/// limits in a report from before 1.0.0-preview9, and their percentages are 0.
/// </summary>
public sealed record ReportPercentages(
    double Killed,
    double Timeout,
    double HitLimit,
    double Survived,
    double NoCoverage,
    double Pending,
    double? MutationScore,
    double? CoveredScore)
{
    /// <summary>The percentages of a tally.</summary>
    public static ReportPercentages From(MutationScore score) => new(
        Round(score.PercentOfTotal(score.Killed)),
        score.Stopped == 0 ? 0 : Round(score.PercentOfTotal(score.Timeout)),
        score.Stopped == 0 ? 0 : Round(score.PercentOfTotal(score.HitLimit)),
        Round(score.PercentOfTotal(score.Survived)),
        Round(score.PercentOfTotal(score.NoCoverage)),
        Round(score.PercentOfTotal(score.Pending)),
        score.Score is { } s ? Round(s) : null,
        score.CoveredScore is { } c ? Round(c) : null);

    private static double Round(double value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
}

/// <summary>The thresholds a run used, and how its mutation score fared against them.</summary>
/// <param name="High">The lowest good score.</param>
/// <param name="Low">The lowest score that is only a warning.</param>
/// <param name="Break">The run fails below this score; 0 never fails.</param>
/// <param name="Level">good (at or above high), warning (at or above low) or danger (below low); null without a score.</param>
/// <param name="Passed">False when the score is below the break threshold, so the run exits with code 3.</param>
public sealed record ReportThresholds(double High, double Low, double Break, string? Level, bool Passed)
{
    /// <summary>Judges <paramref name="score"/> by <paramref name="thresholds"/>.</summary>
    public static ReportThresholds From(MutationThresholds thresholds, double? score)
    {
        ArgumentNullException.ThrowIfNull(thresholds);
        return new(thresholds.High, thresholds.Low, thresholds.Break, thresholds.Classify(score), !thresholds.Breaks(score));
    }

    /// <summary>The thresholds themselves.</summary>
    public MutationThresholds ToThresholds() => new(High, Low, Break);
}

/// <summary>A mutated project.</summary>
public sealed record ReportProject(string Name, string Path, string Language, string? ArtifactPath, IReadOnlyList<string> Errors, IReadOnlyList<ReportFile> Files)
{
    /// <summary>The mutants the equivalent-mutant filters dropped in this project; null when there were none.</summary>
    public IReadOnlyList<EquivalentMutant>? EquivalentMutants { get; init; }

    /// <summary>The project's line, branch and method coverage, with each file's. Null when it was not measured.</summary>
    public ReportCoverage? Coverage { get; init; }
}

/// <summary>A mutated file.</summary>
public sealed record ReportFile(string Path, IReadOnlyList<Mutant> Mutants);

/// <summary>Writes <see cref="MutantKey"/> as a hex string.</summary>
public sealed class MutantKeyJsonConverter : JsonConverter<MutantKey>
{
    /// <inheritdoc />
    public override MutantKey Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        MutantKey.Parse(reader.GetString() ?? throw new JsonException("A mutant key must be a string."));

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, MutantKey value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteStringValue(value.ToString());
    }
}

/// <summary>Source-generated JSON metadata for the report, so serialization is reflection-free and AOT-safe.</summary>
[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    UseStringEnumConverter = true,
    Converters = [typeof(MutantKeyJsonConverter)])]
[JsonSerializable(typeof(MutationReport))]
public sealed partial class ReportJsonContext : JsonSerializerContext;
