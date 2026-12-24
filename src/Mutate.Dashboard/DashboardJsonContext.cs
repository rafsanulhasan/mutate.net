using System.Text.Json.Serialization;

namespace MutateNet.Dashboard;

/// <summary>An API error.</summary>
internal sealed record ApiError(string Error);

/// <summary>The answer to an upload: where to see the report, and its score.</summary>
internal sealed record UploadResult(string Href, string Project, string Version, string? Module, double? Score);

/// <summary>The health endpoint's answer.</summary>
internal sealed record HealthResult(string Status, string Version);

/// <summary>Source-generated JSON metadata for the API's own types.</summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(ApiError))]
[JsonSerializable(typeof(UploadResult))]
[JsonSerializable(typeof(HealthResult))]
[JsonSerializable(typeof(IReadOnlyList<ScorePoint>))]
[JsonSerializable(typeof(IReadOnlyList<ProjectSummary>))]
[JsonSerializable(typeof(IReadOnlyList<VersionSummary>))]
[JsonSerializable(typeof(IReadOnlyList<AddedProject>))]
internal sealed partial class DashboardJsonContext : JsonSerializerContext;
