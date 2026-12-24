using System.Diagnostics;
using System.Text;
using MutateNet.Core;

namespace MutateNet.Cli;

/// <summary>The files that differ from a git ref: committed, staged, unstaged and untracked changes.</summary>
internal static class GitChanges
{
    /// <summary>Full paths of every changed file in the repository that contains <paramref name="directory"/>.</summary>
    public static async Task<HashSet<string>> SinceAsync(string directory, string gitRef, CancellationToken cancellationToken)
    {
        string root = (await GitAsync(directory, ["rev-parse", "--show-toplevel"], cancellationToken).ConfigureAwait(false)).Trim();
        // -z: git would otherwise put names with non-ASCII letters, quotes or tabs in quotes, with escapes.
        // Diffing the ref against the working tree covers commits since the ref and uncommitted edits alike.
        string diff = await GitAsync(root, ["diff", "--name-only", "--no-renames", "-z", gitRef, "--"], cancellationToken).ConfigureAwait(false);
        string untracked = await GitAsync(root, ["ls-files", "--others", "--exclude-standard", "-z"], cancellationToken).ConfigureAwait(false);
        var files = new HashSet<string>(StringComparer.FromComparison(Platform.PathComparison(OperatingSystem.IsWindows())));
        foreach (string file in new[] { diff, untracked }.SelectMany(files => files.Split('\0', StringSplitOptions.RemoveEmptyEntries)))
        {
            files.Add(Path.GetFullPath(Path.Combine(root, file)));
        }

        return files;
    }

    /// <summary>Runs git in a folder and returns its output. Throws with what it says when it fails.</summary>
    internal static async Task<string> GitAsync(string directory, IEnumerable<string> args, CancellationToken cancellationToken)
    {
        var info = new ProcessStartInfo("git") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, WorkingDirectory = directory, StandardOutputEncoding = Encoding.UTF8 };
        foreach (string arg in args)
        {
            info.ArgumentList.Add(arg);
        }

        using Process process = Process.Start(info)!; // null only for a file that the shell opens
        Task<string> stdout = process.StandardOutput.ReadToEndAsync(cancellationToken);
        Task<string> stderr = process.StandardError.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"git {string.Join(' ', info.ArgumentList)} failed: {(await stderr.ConfigureAwait(false)).Trim()}");
        }

        return await stdout.ConfigureAwait(false);
    }
}
