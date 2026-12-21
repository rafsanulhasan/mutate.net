namespace MutateNet.Dashboard;

/// <summary>
/// A project and version taken from a URL path. Both may contain slashes (github.com/owner/repo, feature/login), so:
/// <list type="bullet">
/// <item>two segments are the project and the version, each URL-encoded as one segment (%2F for a slash) — what the reporter sends;</item>
/// <item>otherwise, when the first segment is a host name (has a dot), the first three segments are the project
/// (host/owner/repo) and the rest is the version, as on the Stryker dashboard;</item>
/// <item>otherwise the first segment is the project and the rest is the version.</item>
/// </list>
/// </summary>
internal readonly record struct ReportPath(string Project, string Version)
{
    /// <summary>The longest project name or version accepted.</summary>
    public const int MaxLength = 512;

    /// <summary>Parses the still URL-encoded path after the route prefix.</summary>
    public static bool TryParse(string rawPath, out ReportPath path)
    {
        path = default;
        string[] segments = Segments(rawPath);
        if (segments.Length < 2)
        {
            return false;
        }

        int projectSegments = segments.Length == 2 ? 1
            : segments[0].Contains('.', StringComparison.Ordinal) && !segments[0].Contains('/', StringComparison.Ordinal) && segments.Length >= 4 ? 3
            : 1;
        string project = string.Join('/', segments[..projectSegments]);
        string version = string.Join('/', segments[projectSegments..]);
        if (!IsValidName(project) || !IsValidName(version))
        {
            return false;
        }

        path = new ReportPath(project, version);
        return true;
    }

    /// <summary>Parses a path that holds only a project.</summary>
    public static bool TryParseProject(string rawPath, out string project)
    {
        project = string.Join('/', Segments(rawPath));
        return IsValidName(project);
    }

    /// <summary>True for a non-empty name of reasonable length without control characters.</summary>
    public static bool IsValidName(string name) =>
        name.Length is > 0 and <= MaxLength && !name.Any(char.IsControl);

    /// <summary>The path segment for a project or version: one segment, slashes encoded.</summary>
    public static string Encode(string name) => Uri.EscapeDataString(name);

    private static string[] Segments(string rawPath)
    {
        int query = rawPath.IndexOf('?', StringComparison.Ordinal);
        if (query >= 0)
        {
            rawPath = rawPath[..query];
        }

        return [.. rawPath.Split('/', StringSplitOptions.RemoveEmptyEntries).Select(Uri.UnescapeDataString)];
    }
}
