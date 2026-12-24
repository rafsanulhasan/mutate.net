using System.Globalization;

namespace MutateNet.Dashboard;

/// <summary>Addresses of the dashboard's pages, relative to its own, and how the pages write times.</summary>
public static class Links
{
    /// <summary>The sign-in page, which goes on to a page of the dashboard, given with its path from the host.</summary>
    public static string SignIn(string returnTo) => "sign-in?return=" + Uri.EscapeDataString(returnTo);

    /// <summary>A project's page.</summary>
    public static string Project(string project) => "projects/" + ReportPath.Encode(project);

    /// <summary>A project's page with one version's history.</summary>
    public static string History(string project, string version) => $"{Project(project)}?version={Uri.EscapeDataString(version)}";

    /// <summary>A version's report page.</summary>
    public static string Report(string project, string version, string? module = null) => Of("reports", project, version, module);

    /// <summary>The report itself, which its page shows in a frame.</summary>
    public static string ReportDocument(string project, string version, string? module = null) => Of("report-html", project, version, module);

    /// <summary>The report's JSON.</summary>
    public static string Json(string project, string version, string? module = null) => Of("api/reports", project, version, module);

    /// <summary>A version's badge.</summary>
    public static string Badge(string project, string version, string? module = null) => Of("api/badges", project, version, module);

    /// <summary>A live run.</summary>
    public static string Live(string id) => "live/" + Uri.EscapeDataString(id);

    /// <summary>
    /// A badge link for READMEs: host/owner/repo/version unencoded when the project has that shape (it then parses
    /// back the same way), else the encoded form.
    /// </summary>
    public static string ReadableBadge(string project, string version)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(version);
        string[] parts = project.Split('/');
        bool hostOwnerRepo = parts.Length == 3 && parts[0].Contains('.', StringComparison.Ordinal) && parts.All(p => p.Length > 0);
        bool plainVersion = version.Split('/').All(p => p.Length > 0);
        return hostOwnerRepo && plainVersion
            ? "api/badges/" + string.Join('/', parts.Concat(version.Split('/')).Select(Uri.EscapeDataString))
            : Badge(project, version);
    }

    /// <summary>
    /// The part of an address after <paramref name="prefix"/>, still URL-encoded: route values are decoded, and then a
    /// slash inside a project's name looks like any other.
    /// </summary>
    public static string Rest(string relativeAddress, string prefix)
    {
        ArgumentNullException.ThrowIfNull(relativeAddress);
        ArgumentNullException.ThrowIfNull(prefix);
        string path = relativeAddress.Split('?', '#')[0];
        return path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? path[prefix.Length..] : "";
    }

    /// <summary>A time as the pages show it.</summary>
    public static string Time(DateTimeOffset time) => time.UtcDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + " UTC";

    private static string Of(string page, string project, string version, string? module) =>
        $"{page}/{ReportPath.Encode(project)}/{ReportPath.Encode(version)}{(module is { Length: > 0 } ? "?module=" + Uri.EscapeDataString(module) : "")}";
}
