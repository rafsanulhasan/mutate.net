using System.Diagnostics;
using System.Text;
using MutateNet.Core;

namespace MutateNet.Cli;

/// <summary>The files that differ from a git ref: committed, staged, unstaged and untracked changes.</summary>
internal static class GitChanges
{
    /// <summary>
    /// Full paths of every file in the repository that contains <paramref name="directory"/> that changed since the current
    /// branch left <paramref name="gitRef"/>. What others added to that branch since is not a change of this one.
    /// </summary>
    /// <param name="directory">A folder in the repository.</param>
    /// <param name="gitRef">A branch, a tag or a commit.</param>
    /// <param name="cancellationToken">Stops git.</param>
    /// <param name="note">Told when the two have no commit in common, and so are compared as they are.</param>
    public static async Task<HashSet<string>> SinceAsync(string directory, string gitRef, CancellationToken cancellationToken, Action<string>? note = null)
    {
        string root = (await GitAsync(directory, ["rev-parse", "--show-toplevel"], cancellationToken)).Trim();
        string from = await MergeBaseAsync(root, gitRef, cancellationToken) ?? "";
        if (from.Length == 0)
        {
            from = gitRef;
            note?.Invoke($"note: --since {gitRef}: no commit in common with the current branch was found (a shallow clone has none; fetch the history with 'git fetch --unshallow'). Comparing with {gitRef} as it is, so files that only changed there count too.");
        }

        // -z: git would otherwise put names with non-ASCII letters, quotes or tabs in quotes, with escapes.
        // Diffing the ref against the working tree covers commits since then and uncommitted edits alike.
        string diff = await GitAsync(root, ["diff", "--name-only", "--no-renames", "-z", from, "--"], cancellationToken);
        string untracked = await GitAsync(root, ["ls-files", "--others", "--exclude-standard", "-z"], cancellationToken);
        var files = new HashSet<string>(StringComparer.FromComparison(Platform.PathComparison(OperatingSystem.IsWindows())));
        foreach (string file in new[] { diff, untracked }.SelectMany(files => files.Split('\0', StringSplitOptions.RemoveEmptyEntries)))
        {
            files.Add(Path.GetFullPath(Path.Combine(root, file)));
        }

        return files;
    }

    /// <summary>The last commit that a ref and the current branch have in common; null when there is none.</summary>
    private static async Task<string?> MergeBaseAsync(string root, string gitRef, CancellationToken cancellationToken)
    {
        // Fails for a ref that is not there; merge-base then says less about it.
        await GitAsync(root, ["rev-parse", "--verify", "--quiet", "--end-of-options", gitRef + "^{commit}"], cancellationToken, $"'{gitRef}' is no branch, tag or commit here");
        try
        {
            return (await GitAsync(root, ["merge-base", gitRef, "HEAD"], cancellationToken)).Trim();
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>Runs git in a folder and returns its output. Throws with what it says when it fails.</summary>
    internal static async Task<string> GitAsync(string directory, IEnumerable<string> args, CancellationToken cancellationToken, string? failure = null)
    {
        var info = new ProcessStartInfo("git") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, WorkingDirectory = directory, StandardOutputEncoding = Encoding.UTF8 };
        foreach (string arg in args)
        {
            info.ArgumentList.Add(arg);
        }

        using Process process = Process.Start(info)!; // null only for a file that the shell opens
        Task<string> stdout = process.StandardOutput.ReadToEndAsync(cancellationToken);
        Task<string> stderr = process.StandardError.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken);
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(failure ?? $"git {string.Join(' ', info.ArgumentList)} failed: {(await stderr).Trim()}");
        }

        return await stdout;
    }
}
