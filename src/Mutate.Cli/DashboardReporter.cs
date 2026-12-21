using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text.Json;
using MutateNet.Core;

namespace MutateNet.Cli;

/// <summary>The <c>dashboard</c> section of mutate.json: where to upload the report.</summary>
public sealed class DashboardConfig
{
    /// <summary>The dashboard's address, such as https://mutate.example.com.</summary>
    public string? BaseUrl { get; set; }

    /// <summary>The project name, such as github.com/owner/repo. Null: from CI variables or the git remote.</summary>
    public string? Project { get; set; }

    /// <summary>The version: a branch, tag or commit. Null: from CI variables or the current git branch.</summary>
    public string? Version { get; set; }

    /// <summary>An optional module, for repositories that upload one report per project.</summary>
    public string? Module { get; set; }
}

/// <summary>Where a report goes on a dashboard.</summary>
internal sealed record DashboardTarget(string BaseUrl, string Project, string Version, string? Module)
{
    /// <summary>The upload address: project and version each URL-encoded as one path segment.</summary>
    public Uri ReportUri => new(
        $"{BaseUrl.TrimEnd('/')}/api/reports/{Uri.EscapeDataString(Project)}/{Uri.EscapeDataString(Version)}{(Module is { Length: > 0 } m ? "?module=" + Uri.EscapeDataString(m) : "")}");
}

/// <summary>Uploads a report to a mutate.net dashboard (src/Mutate.Dashboard), and works out where it goes.</summary>
internal static class DashboardReporter
{
    /// <summary>The environment variable that holds the upload key.</summary>
    public const string ApiKeyVariable = "MUTATE_DASHBOARD_API_KEY";

    /// <summary>The environment variable that can hold the dashboard's address.</summary>
    public const string UrlVariable = "MUTATE_DASHBOARD_URL";

    /// <summary>Runs git with arguments and returns its trimmed output, or null when it fails.</summary>
    public delegate Task<string?> GitRunner(IReadOnlyList<string> arguments, CancellationToken cancellationToken);

    /// <summary>
    /// Works out the target: values given on the command line or in mutate.json first, then CI variables
    /// (GitHub Actions, GitLab CI, Azure Pipelines, Bitbucket Pipelines), then the git remote and branch.
    /// Returns the target, or the reason there is none.
    /// </summary>
    public static async Task<(DashboardTarget? Target, string? Problem)> ResolveAsync(
        string? baseUrl,
        string? project,
        string? version,
        string? module,
        Func<string, string?> environment,
        GitRunner git,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(git);
        baseUrl = Blank(baseUrl) ?? Blank(environment(UrlVariable));
        if (baseUrl is null)
        {
            return (null, $"no dashboard address: pass --dashboard-url, set dashboard.baseUrl in {MutateConfig.FileName} or {UrlVariable}.");
        }

        if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out Uri? parsed) || parsed.Scheme is not ("http" or "https"))
        {
            return (null, $"the dashboard address '{baseUrl}' is not an http or https URL.");
        }

        project = Blank(project) ?? ProjectFromEnvironment(environment);
        if (project is null && await git(["config", "--get", "remote.origin.url"], cancellationToken).ConfigureAwait(false) is { Length: > 0 } remote)
        {
            project = NormalizeRemote(remote);
        }

        version = Blank(version) ?? VersionFromEnvironment(environment);
        if (version is null && await git(["rev-parse", "--abbrev-ref", "HEAD"], cancellationToken).ConfigureAwait(false) is { Length: > 0 } branch)
        {
            // A detached HEAD (a tag or commit checkout) has no branch name: use the commit.
            version = branch == "HEAD" ? await git(["rev-parse", "HEAD"], cancellationToken).ConfigureAwait(false) : branch;
        }

        if (project is null)
        {
            return (null, $"no dashboard project: pass --dashboard-project or set dashboard.project in {MutateConfig.FileName} (no CI variable or git remote to take it from).");
        }

        if (Blank(version) is null)
        {
            return (null, $"no dashboard version: pass --dashboard-version or set dashboard.version in {MutateConfig.FileName} (no CI variable or git branch to take it from).");
        }

        return (new DashboardTarget(baseUrl, project, version!, Blank(module)), null);
    }

    /// <summary>The project from CI variables, as host/owner/repo; null outside CI.</summary>
    public static string? ProjectFromEnvironment(Func<string, string?> environment)
    {
        ArgumentNullException.ThrowIfNull(environment);
        if (Blank(environment("GITHUB_REPOSITORY")) is { } github)
        {
            string host = Uri.TryCreate(environment("GITHUB_SERVER_URL"), UriKind.Absolute, out Uri? server) ? server.Host : "github.com";
            return $"{host}/{github}";
        }

        if (Blank(environment("CI_PROJECT_PATH")) is { } gitlab)
        {
            return $"{Blank(environment("CI_SERVER_HOST")) ?? "gitlab.com"}/{gitlab}";
        }

        if (Blank(environment("BITBUCKET_REPO_FULL_NAME")) is { } bitbucket)
        {
            return $"bitbucket.org/{bitbucket}";
        }

        return Blank(environment("BUILD_REPOSITORY_URI")) is { } azure ? NormalizeRemote(azure) : null;
    }

    /// <summary>The branch or tag from CI variables (the source branch for pull requests); null outside CI.</summary>
    public static string? VersionFromEnvironment(Func<string, string?> environment)
    {
        ArgumentNullException.ThrowIfNull(environment);
        string[] variables =
        [
            "GITHUB_HEAD_REF", "GITHUB_REF_NAME",
            "CI_MERGE_REQUEST_SOURCE_BRANCH_NAME", "CI_COMMIT_REF_NAME",
            "BITBUCKET_BRANCH", "BITBUCKET_TAG",
            "SYSTEM_PULLREQUEST_SOURCEBRANCH", "BUILD_SOURCEBRANCH",
        ];
        foreach (string variable in variables)
        {
            if (Blank(environment(variable)) is { } value)
            {
                foreach (string prefix in (string[])["refs/heads/", "refs/tags/"])
                {
                    if (value.StartsWith(prefix, StringComparison.Ordinal))
                    {
                        return value[prefix.Length..];
                    }
                }

                return value;
            }
        }

        return null;
    }

    /// <summary>
    /// A git remote as host/path, without scheme, user, port or .git: git@github.com:owner/repo.git and
    /// https://user@github.com/owner/repo both become github.com/owner/repo.
    /// </summary>
    public static string? NormalizeRemote(string remote)
    {
        ArgumentNullException.ThrowIfNull(remote);
        string value = remote.Trim();
        string? host;
        string path;
        if (!value.Contains("://", StringComparison.Ordinal) && value.IndexOf(':', StringComparison.Ordinal) is int colon and > 0)
        {
            // scp-like syntax: [user@]host:path
            string authority = value[..colon];
            host = authority[(authority.LastIndexOf('@') + 1)..];
            path = value[(colon + 1)..];
        }
        else if (Uri.TryCreate(value, UriKind.Absolute, out Uri? uri) && uri.Host.Length > 0)
        {
            host = uri.Host;
            path = Uri.UnescapeDataString(uri.AbsolutePath);
        }
        else
        {
            return null;
        }

        path = path.Trim('/');
        if (path.EndsWith(".git", StringComparison.OrdinalIgnoreCase))
        {
            path = path[..^4];
        }

        return path.Length == 0 ? null : $"{host}/{path}";
    }

    /// <summary>
    /// Uploads the report, with the source of every mutated file so the dashboard can show it. Returns the report's
    /// address on the dashboard; throws <see cref="DashboardUploadException"/> when the dashboard refuses it.
    /// </summary>
    public static async Task<string?> UploadAsync(
        HttpClient client,
        DashboardTarget target,
        string apiKey,
        MutationReport report,
        Func<ReportProject, string, string?> readSource,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(readSource);
        var sources = new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.Ordinal);
        foreach (ReportProject project in report.Projects)
        {
            var files = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (ReportFile file in project.Files)
            {
                if (readSource(project, file.Path) is { } text)
                {
                    files[file.Path] = text;
                }
            }

            sources[project.Path] = files;
        }

        using var content = new ByteArrayContent(ReportUploadDocument.ToUtf8Bytes(report, sources));
        content.Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };
        using var request = new HttpRequestMessage(HttpMethod.Put, target.ReportUri) { Content = content };
        request.Headers.Add("X-Api-Key", apiKey);
        using HttpResponseMessage response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
        string body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            string reason = ErrorMessage(body) ?? (body.Length > 300 ? body[..300] : body);
            throw new DashboardUploadException($"the dashboard answered {(int)response.StatusCode} {response.ReasonPhrase}{(reason.Length > 0 ? ": " + reason : "")}");
        }

        return Property(body, "href");
    }

    /// <summary>Runs git in a folder: the default <see cref="GitRunner"/>.</summary>
    public static GitRunner GitIn(string directory) => async (arguments, cancellationToken) =>
    {
        try
        {
            var info = new ProcessStartInfo("git") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, WorkingDirectory = directory };
            foreach (string argument in arguments)
            {
                info.ArgumentList.Add(argument);
            }

            using Process process = Process.Start(info) ?? throw new InvalidOperationException("Could not start git.");
            Task<string> stdout = process.StandardOutput.ReadToEndAsync(cancellationToken);
            _ = process.StandardError.ReadToEndAsync(cancellationToken);
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            return process.ExitCode == 0 ? Blank(await stdout.ConfigureAwait(false)) : null;
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or IOException)
        {
            return null;
        }
    };

    private static string? ErrorMessage(string body) => Property(body, "error");

    private static string? Property(string body, string name)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(body);
            return document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty(name, out JsonElement value)
                && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

/// <summary>The dashboard refused an upload.</summary>
public sealed class DashboardUploadException : Exception
{
    /// <summary>Creates the exception.</summary>
    public DashboardUploadException()
    {
    }

    /// <summary>Creates the exception with a message.</summary>
    public DashboardUploadException(string message)
        : base(message)
    {
    }

    /// <summary>Creates the exception with a message and a cause.</summary>
    public DashboardUploadException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
