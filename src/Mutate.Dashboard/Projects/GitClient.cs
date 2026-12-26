using System.Text;
using MutateNet.Core;

namespace MutateNet.Dashboard;

/// <summary>What the dashboard could not do with a project, in words for the person who added it.</summary>
internal sealed class ProjectException(string message) : Exception(message);

/// <summary>The commit a folder now has, and the name of the branch or tag it came from.</summary>
internal sealed record Checkout(string Commit, string Version);

/// <summary>Keeps a copy of a repository's newest commit with the git program, without its history.</summary>
/// <param name="credentials">What to sign in with, by address.</param>
/// <param name="command">The git program.</param>
/// <param name="protocols">The protocols git may use, separated by colons.</param>
internal sealed class GitClient(IReadOnlyList<GitCredential> credentials, string command = "git", string protocols = "https:http:ssh")
{
    private static readonly TimeSpan s_fetchLimit = TimeSpan.FromMinutes(15);

    /// <summary>How long a command may take that only looks.</summary>
    internal TimeSpan LookLimit { get; init; } = TimeSpan.FromMinutes(1);

    /// <summary>Brings <paramref name="folder"/> to the newest commit of a branch or tag, or of the default branch when it is empty.</summary>
    public async Task<Checkout> UpdateAsync(string address, string branch, string folder, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(folder);
        string[] wanted = branch.Length == 0 ? ["HEAD"] : [$"refs/heads/{branch}", $"refs/tags/{branch}"];
        string listed = await GitAsync(folder, LookLimit, cancellationToken, ["ls-remote", "--symref", "--", address, .. wanted]);
        (string commit, string reference, string version) = Newest(listed, branch)
            ?? throw new ProjectException(branch.Length == 0 ? "The repository has no commits." : $"The repository has no branch or tag '{branch}'.");

        // A copy has the hash of its repository, SHA-1 or SHA-256, for good. A repository moved to the other needs a new one.
        string format = commit.Length == 64 ? "sha256" : "sha1";
        string own = Path.Combine(folder, ".git");
        if (Directory.Exists(own) && (await RunAsync(folder, LookLimit, cancellationToken, "rev-parse", "--show-object-format")).Output.Trim() != format)
        {
            ProjectWorker.DeleteFolder(own);
        }

        if (!Directory.Exists(own))
        {
            await GitAsync(folder, LookLimit, cancellationToken, "init", "--quiet", "--template=", "--object-format=" + format);
        }
        else if (await HeadAsync(folder, cancellationToken) == commit)
        {
            return new Checkout(commit, version);
        }

        await GitAsync(folder, s_fetchLimit, cancellationToken, "fetch", "--quiet", "--depth=1", "--no-tags", "--no-recurse-submodules", "--", address, reference);
        await GitAsync(folder, s_fetchLimit, cancellationToken, "checkout", "--quiet", "--force", "--detach", "FETCH_HEAD");
        // Not the ignored files: what a run built stays, so that the next one builds less.
        await GitAsync(folder, s_fetchLimit, cancellationToken, "clean", "--quiet", "-ffd");
        return new Checkout((await HeadAsync(folder, cancellationToken))!, version);
    }

    // Lines are "ref: refs/heads/main<tab>HEAD" and "<commit><tab><ref>". A branch wins over a tag of the same name.
    private static (string Commit, string Reference, string Version)? Newest(string listed, string branch)
    {
        const string symbolic = "ref: refs/heads/";
        string? version = branch.Length > 0 ? branch : null;
        (string Commit, string Reference)? found = null;
        foreach (string[] parts in listed.Split('\n').Select(line => line.Split('\t')).Where(parts => parts.Length == 2))
        {
            if (parts[0].StartsWith("ref: ", StringComparison.Ordinal))
            {
                version ??= parts[0].StartsWith(symbolic, StringComparison.Ordinal) ? parts[0][symbolic.Length..] : null;
            }
            else
            {
                found ??= (parts[0], parts[1]);
            }
        }

        return found is { } f ? (f.Commit, f.Reference, version ?? f.Commit) : null;
    }

    private async Task<string?> HeadAsync(string folder, CancellationToken cancellationToken)
    {
        ProcessResult result = await RunAsync(folder, LookLimit, cancellationToken, "rev-parse", "--verify", "--quiet", "HEAD");
        return result.ExitCode == 0 ? result.Output.Trim() : null;
    }

    private async Task<string> GitAsync(string folder, TimeSpan limit, CancellationToken cancellationToken, params string[] arguments)
    {
        ProcessResult result = await RunAsync(folder, limit, cancellationToken, arguments);
        return result.TimedOut ? throw new ProjectException($"git {arguments[0]} took longer than {limit.TotalMinutes} minutes.")
            : result.ExitCode == 0 ? result.Output
            : throw new ProjectException($"git {arguments[0]} failed: {Shorten(result.Error.Trim())}{(NeedsSignIn(result.Error) ? "\nThere is no such repository, or it is private. For a private one, put a token in the dashboard's settings, under Projects:GitCredentials." : "")}");
    }

    private async Task<ProcessResult> RunAsync(string folder, TimeSpan limit, CancellationToken cancellationToken, params string[] arguments)
    {
        Dictionary<string, string?> variables = Variables();
        // A copy whose .git is damaged is not one for git, which then looks in the folders above it: the checkout and the clean
        // would throw away the changes of a repository that the dashboard's data happens to be in.
        variables["GIT_CEILING_DIRECTORIES"] = Path.GetDirectoryName(Path.GetFullPath(folder));
        try
        {
            return await ProcessRunner.RunAsync(command, arguments, folder, variables, limit, cancellationToken);
        }
        catch (InvalidOperationException)
        {
            throw new ProjectException("The dashboard needs git to read a repository, and its machine has no git program on the PATH.");
        }
    }

    // Settings go in variables: arguments are visible to everyone on the machine, and the copy's own config stays clean.
    internal Dictionary<string, string?> Variables()
    {
        var variables = new Dictionary<string, string?>
        {
            // Nobody is there to answer a question.
            ["GIT_TERMINAL_PROMPT"] = "0",
            ["GCM_INTERACTIVE"] = "never",
            ["GIT_ASKPASS"] = null,
            ["SSH_ASKPASS"] = null,
            ["GIT_ALLOW_PROTOCOL"] = protocols,
            ["GIT_LFS_SKIP_SMUDGE"] = "1",
            ["GIT_DIR"] = null,
            ["GIT_WORK_TREE"] = null,
            ["GIT_INDEX_FILE"] = null,
        };
        if (Environment.GetEnvironmentVariable("GIT_SSH_COMMAND") is null)
        {
            variables["GIT_SSH_COMMAND"] = "ssh -o BatchMode=yes";
        }

        List<(string Key, string Value)> settings = [("core.longpaths", "true")];
        foreach (GitCredential credential in credentials)
        {
            string token = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{credential.UserName}:{credential.Token}"));
            settings.Add(($"http.{credential.Url}.extraHeader", $"Authorization: Basic {token}"));
        }

        variables["GIT_CONFIG_COUNT"] = settings.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);
        for (int i = 0; i < settings.Count; i++)
        {
            variables[$"GIT_CONFIG_KEY_{i}"] = settings[i].Key;
            variables[$"GIT_CONFIG_VALUE_{i}"] = settings[i].Value;
        }

        return variables;
    }

    private static bool NeedsSignIn(string error) =>
        error.Contains("could not read Username", StringComparison.Ordinal) || error.Contains("Authentication failed", StringComparison.Ordinal);

    private static string Shorten(string text) => text.Length > 1000 ? text[..1000] + "…" : text;
}
