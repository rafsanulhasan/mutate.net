using System.Globalization;

namespace MutateNet.Dashboard;

/// <summary>The dashboard's settings, read from the <c>Dashboard</c> configuration section (appsettings.json or <c>Dashboard__*</c> environment variables).</summary>
internal sealed class DashboardOptions
{
    /// <summary>The configuration section.</summary>
    public const string Section = "Dashboard";

    /// <summary>The SQLite database file. Relative paths are resolved against the content root.</summary>
    public string Database { get; init; } = "data/dashboard.db";

    /// <summary>Keys that may upload reports for any project: plain keys, or <c>sha256:&lt;hex&gt;</c> hashes of them.</summary>
    public IReadOnlyList<string> ApiKeys { get; init; } = [];

    /// <summary>Keys that may upload reports for one project only.</summary>
    public IReadOnlyList<ProjectApiKey> ProjectApiKeys { get; init; } = [];

    /// <summary>A score at or above this is good (green badge).</summary>
    public double HighThreshold { get; init; } = 80;

    /// <summary>A score below this is bad (red badge); between the two it is a warning (orange badge).</summary>
    public double LowThreshold { get; init; } = 60;

    /// <summary>The largest report body accepted, in bytes.</summary>
    public long MaxReportBytes { get; init; } = 50L * 1024 * 1024;

    /// <summary>Reads the options from configuration.</summary>
    public static DashboardOptions From(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        IConfigurationSection section = configuration.GetSection(Section);
        var projectKeys = new List<ProjectApiKey>();
        foreach (IConfigurationSection entry in section.GetSection("ProjectApiKeys").GetChildren())
        {
            string? project = entry["Project"];
            if (!string.IsNullOrWhiteSpace(project))
            {
                projectKeys.AddRange(List(entry, "Key").Concat(List(entry, "Keys")).Select(key => new ProjectApiKey(project.Trim(), key)));
            }
        }

        return new DashboardOptions
        {
            Database = section["Database"] is { Length: > 0 } database ? database : "data/dashboard.db",
            ApiKeys = List(section, "ApiKeys"),
            ProjectApiKeys = projectKeys,
            HighThreshold = Number(section["Thresholds:High"]) ?? 80,
            LowThreshold = Number(section["Thresholds:Low"]) ?? 60,
            MaxReportBytes = (long?)Number(section["MaxReportBytes"]) ?? 50L * 1024 * 1024,
        };
    }

    // A list is either array entries (ApiKeys:0, ApiKeys:1) or one comma-separated value (ApiKeys=a,b), which is
    // easier to pass as a single environment variable. An empty JSON array shows up as an empty value.
    private static List<string> List(IConfigurationSection section, string key)
    {
        IConfigurationSection child = section.GetSection(key);
        IEnumerable<string?> values = child.Value is { Length: > 0 } single ? single.Split(',') : child.GetChildren().Select(c => c.Value);
        return [.. values.Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v!.Trim())];
    }

    private static double? Number(string? value) =>
        double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double number) ? number : null;
}

/// <summary>An API key that may upload reports for one project.</summary>
internal sealed record ProjectApiKey(string Project, string Key);
