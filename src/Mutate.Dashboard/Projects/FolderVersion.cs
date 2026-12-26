using MutateNet.Core;

namespace MutateNet.Dashboard;

/// <summary>Which version a folder's reports are for: the branch that is checked out in it. It needs no git program.</summary>
internal static class FolderVersion
{
    /// <summary>The version of a folder that is in no repository.</summary>
    public const string None = "local";

    /// <summary>The branch, the commit when no branch is checked out, or <see cref="None"/>.</summary>
    public static string Of(string folder)
    {
        const string branch = "ref: refs/heads/", elsewhere = "gitdir: ";
        for (string? at = folder; at is not null; at = Path.GetDirectoryName(at))
        {
            string git = Path.Combine(at, ".git");
            if (ReadableFile.Text(git)?.Trim() is { } link && link.StartsWith(elsewhere, StringComparison.Ordinal))
            {
                // A worktree or a submodule.
                git = Path.GetFullPath(link[elsewhere.Length..], at);
            }

            if (ReadableFile.Text(Path.Combine(git, "HEAD"))?.Trim() is { } text)
            {
                text = text.StartsWith(branch, StringComparison.Ordinal) ? text[branch.Length..] : text;
                return ReportPath.IsValidName(text) ? text : None;
            }
        }

        return None;
    }
}
