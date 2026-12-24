using System.Globalization;

namespace MutateNet.Dashboard;

/// <summary>The dashboard's settings, read from the <c>Dashboard</c> configuration section (appsettings.json or <c>Dashboard__*</c> environment variables).</summary>
internal sealed record DashboardOptions
{
    /// <summary>The configuration section.</summary>
    public const string Section = "Dashboard";

    /// <summary>The SQLite database file. Relative paths are resolved against the content root.</summary>
    public string Database { get; init; } = "data/dashboard.db";

    /// <summary>Keys that may upload reports for any project: plain keys, or <c>sha256:&lt;hex&gt;</c> hashes of them.</summary>
    public IReadOnlyList<string> ApiKeys { get; init; } = [];

    /// <summary>Keys that may upload reports for one project only.</summary>
    public IReadOnlyList<ProjectApiKey> ProjectApiKeys { get; init; } = [];

    /// <summary>Keys that may add, run and remove projects. Without any, <see cref="ApiKeys"/> may.</summary>
    public IReadOnlyList<string> AdminKeys { get; init; } = [];

    /// <summary>
    /// Keys that may only read. Once there is one, reading needs a key: one of these, <see cref="AdminKeys"/> or
    /// <see cref="ApiKeys"/>. Without any, whoever reaches the dashboard can read it.
    /// </summary>
    public IReadOnlyList<string> ReadKeys { get; init; } = [];

    /// <summary>Whether badges stay readable without a key when the rest needs one, for READMEs.</summary>
    public bool PublicBadges { get; init; }

    /// <summary>The folders that added folders must be in; empty for anywhere.</summary>
    public IReadOnlyList<string> ProjectFolders { get; init; } = [];

    /// <summary>Where the dashboard keeps its copies of repositories and the output of runs; empty for a folder beside the database.</summary>
    public string ProjectData { get; init; } = "";

    /// <summary>How often the added projects are looked at; null for only at the start and when asked.</summary>
    public TimeSpan? CheckInterval { get; init; } = TimeSpan.FromMinutes(15);

    /// <summary>What to sign in to private repositories with.</summary>
    public IReadOnlyList<GitCredential> GitCredentials { get; init; } = [];

    /// <summary>Whether the dashboard may run mutation tests, which executes the added projects' code. Off unless turned on.</summary>
    public bool RunsEnabled { get; init; }

    /// <summary>The mutate.net program; empty for the one on the PATH.</summary>
    public string RunCommand { get; init; } = "";

    /// <summary>When a run is stopped.</summary>
    public TimeSpan RunTimeout { get; init; } = TimeSpan.FromHours(2);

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

        var credentials = new List<GitCredential>();
        foreach (IConfigurationSection entry in section.GetSection("Projects:GitCredentials").GetChildren())
        {
            if (entry["Url"]?.Trim() is not { Length: > 0 } url || entry["Token"]?.Trim() is not { Length: > 0 } token)
            {
                throw new InvalidOperationException($"{entry.Path} needs a Url and a Token.");
            }

            if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? address) || address.Scheme is not ("https" or "http") || address.UserInfo.Length > 0)
            {
                throw new InvalidOperationException($"{entry.Path}:Url must be an http or https address without a user, such as https://github.com.");
            }

            credentials.Add(new GitCredential(address.AbsoluteUri, entry["UserName"]?.Trim() is { Length: > 0 } user ? user : "x-token-auth", token));
        }

        double check = Number(section["Projects:CheckMinutes"]) ?? 15;
        return new DashboardOptions
        {
            AdminKeys = List(section, "AdminKeys"),
            ReadKeys = List(section, "ReadKeys"),
            PublicBadges = bool.TryParse(section["PublicBadges"], out bool badges) && badges,
            ProjectFolders = [.. List(section, "Projects:Folders").Select(Path.GetFullPath)],
            ProjectData = section["Projects:Data"]?.Trim() ?? "",
            CheckInterval = check > 0 ? TimeSpan.FromMinutes(Math.Clamp(check, 0.1, 43_200)) : null,
            GitCredentials = credentials,
            RunsEnabled = bool.TryParse(section["Runs:Enabled"], out bool runs) && runs,
            RunCommand = section["Runs:Command"]?.Trim() ?? "",
            RunTimeout = TimeSpan.FromMinutes(Number(section["Runs:TimeoutMinutes"]) is { } limit and > 0 ? Math.Min(limit, 43_200) : 120),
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

/// <summary>A token for the repositories below an address.</summary>
internal sealed record GitCredential(string Url, string UserName, string Token);
