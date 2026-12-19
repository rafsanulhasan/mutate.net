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

    /// <summary>Builds a report from build results.</summary>
    public static MutationReport Create(string toolVersion, DateTimeOffset startedAt, DateTimeOffset endedAt, IReadOnlyList<MutationBuildResult> results)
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
            projects.Add(new ReportProject(result.ProjectName, result.ProjectPath, result.Language, result.ArtifactPath, result.Errors, files));
            phases.AddRange(result.Timings.Samples.Select(p => new ReportPhase($"{result.ProjectName}:{p.Name}", p.Duration.TotalMilliseconds)
            {
                AllocatedBytes = p.Use?.AllocatedBytes,
                CpuMilliseconds = p.Use?.CpuTime.TotalMilliseconds,
            }));
        }

        return new MutationReport
        {
            ToolVersion = toolVersion,
            StartedAt = startedAt,
            EndedAt = endedAt,
            Phases = phases,
            Projects = projects,
            Score = MutationScore.From(results.SelectMany(r => r.Mutants)),
        };
    }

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
}

/// <summary>A mutated project.</summary>
public sealed record ReportProject(string Name, string Path, string Language, string? ArtifactPath, IReadOnlyList<string> Errors, IReadOnlyList<ReportFile> Files);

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
