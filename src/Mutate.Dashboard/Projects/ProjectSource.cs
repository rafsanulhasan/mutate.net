using MutateNet.Core;

namespace MutateNet.Dashboard;

/// <summary>Where a project's files are.</summary>
internal enum ProjectKind
{
    /// <summary>A folder on the dashboard's machine.</summary>
    Folder,

    /// <summary>A git repository, which the dashboard keeps a copy of.</summary>
    Repository,
}

/// <summary>A project someone added to the dashboard, which looks for its reports by itself.</summary>
/// <param name="Project">The name its reports are kept under.</param>
/// <param name="Kind">A folder or a git repository.</param>
/// <param name="Location">The folder's full path, or the repository's address.</param>
/// <param name="Branch">The branch or tag to follow; empty for the repository's default branch. Always empty for a folder.</param>
/// <param name="Directory">The folder inside it to look for reports and to run in; empty for all of it.</param>
/// <param name="Arguments">More arguments for <c>mutate run</c>.</param>
/// <param name="AddedAt">When it was added.</param>
internal sealed record ProjectSource(string Project, ProjectKind Kind, string Location, string Branch, string Directory, string Arguments, DateTimeOffset AddedAt);

/// <summary>What the dashboard last did with a project.</summary>
/// <param name="CheckedAt">When it last looked for reports.</param>
/// <param name="Commit">The commit it looked at, for a repository.</param>
/// <param name="Reports">How many reports it found there.</param>
/// <param name="Error">What went wrong, or null.</param>
/// <param name="RunAt">When its last run ended.</param>
/// <param name="RunError">Why its last run gave no report, or null.</param>
/// <param name="RunLog">The end of the last run's output.</param>
internal sealed record ProjectState(DateTimeOffset? CheckedAt, string? Commit, int Reports, string? Error, DateTimeOffset? RunAt, string? RunError, string? RunLog)
{
    /// <summary>A project that was just added.</summary>
    public static ProjectState New { get; } = new(null, null, 0, null, null, null, null);
}

/// <summary>An added project and its state.</summary>
internal sealed record TrackedProject(ProjectSource Source, ProjectState State);

/// <summary>Turns a request to add a project into the project, or says what is wrong with it.</summary>
internal static class NewProjectChecks
{
    private static readonly string[] s_reserved = ["-o", "--output", "-r", "--reporter"];

    /// <summary>Checks the request and makes the project, or says what is wrong with it.</summary>
    public static (ProjectSource? Source, string? Problem) ToSource(this NewProject request, IReadOnlyList<string> allowedFolders, DateTimeOffset now)
    {
        string folder = request.Folder?.Trim() ?? "", repository = request.Repository?.Trim() ?? "", branch = request.Branch?.Trim() ?? "";
        string directory = (request.Directory ?? "").Trim().Replace('\\', '/').Trim('/'), arguments = request.Arguments?.Trim() ?? "";
        if (folder.Length == 0 == (repository.Length == 0))
        {
            return (null, "Give a folder or a repository, one of the two.");
        }

        string? defaultName;
        if (folder.Length > 0)
        {
            if (FolderProblem(folder, allowedFolders) is { } folderProblem)
            {
                return (null, folderProblem);
            }

            folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
            if (branch.Length > 0)
            {
                return (null, "A folder has no branch to choose: the dashboard reads what is checked out in it.");
            }

            defaultName = Path.GetFileName(folder);
        }
        else
        {
            if (GitAddress.Problem(repository) is { } addressProblem)
            {
                return (null, addressProblem);
            }

            if (branch.Length > 0 && !GitAddress.IsBranch(branch))
            {
                return (null, $"'{branch}' is not a branch or tag name.");
            }

            defaultName = GitRemote.Normalize(repository);
        }

        if (directory.Split('/').Contains("..") || directory.Any(char.IsControl) || Path.IsPathRooted(directory))
        {
            return (null, "The folder inside the project must be a relative path without '..'.");
        }

        if (CommandArguments.Split(arguments) is not { } split)
        {
            return (null, "The run arguments have a quote that is not closed.");
        }

        if (split.FirstOrDefault(a => s_reserved.Contains(a.Split('=')[0])) is { } reserved)
        {
            return (null, $"The dashboard sets {reserved} itself: leave it out of the run arguments.");
        }

        string name = request.Name?.Trim() is { Length: > 0 } given ? given.Trim('/') : defaultName ?? "";
        return ReportPath.IsValidName(name)
            ? (new ProjectSource(name, folder.Length > 0 ? ProjectKind.Folder : ProjectKind.Repository, folder.Length > 0 ? folder : repository, branch, directory, arguments, now), null)
            : (null, "Give the project a name of at most 512 characters.");
    }

    private static string? FolderProblem(string folder, IReadOnlyList<string> allowed)
    {
        if (folder.Any(char.IsControl) || !Path.IsPathFullyQualified(folder))
        {
            return "Give the folder's full path on the dashboard's machine.";
        }

        // Before looking whether it exists, so that the answer does not tell what is outside the allowed folders.
        return allowed.Count > 0 && !allowed.Any(root => SafePath.Contains(root, folder))
            ? $"The dashboard's settings allow folders in {string.Join(", ", allowed)} only."
            : System.IO.Directory.Exists(folder) ? null : $"The dashboard's machine has no folder {folder} that the dashboard can read.";
    }
}
