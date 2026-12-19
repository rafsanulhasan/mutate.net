using System.Diagnostics;

namespace MutateNet.Cli;

/// <summary>The files that differ from a git ref: committed, staged, unstaged and untracked changes.</summary>
internal static class GitChanges
{
    /// <summary>Full paths of every changed file in the repository that contains <paramref name="directory"/>.</summary>
    public static async Task<HashSet<string>> SinceAsync(string directory, string gitRef, CancellationToken cancellationToken)
    {
        string root = (await GitAsync(directory, ["rev-parse", "--show-toplevel"], cancellationToken).ConfigureAwait(false)).Trim();
        // Diffing the ref against the working tree covers commits since the ref and uncommitted edits alike.
        string diff = await GitAsync(root, ["diff", "--name-only", "--no-renames", gitRef, "--"], cancellationToken).ConfigureAwait(false);
        string untracked = await GitAsync(root, ["ls-files", "--others", "--exclude-standard"], cancellationToken).ConfigureAwait(false);
        var files = new HashSet<string>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        foreach (string line in (diff + "\n" + untracked).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            files.Add(Path.GetFullPath(Path.Combine(root, line)));
        }

        return files;
    }

    private static async Task<string> GitAsync(string directory, IEnumerable<string> args, CancellationToken cancellationToken)
    {
        var info = new ProcessStartInfo("git") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, WorkingDirectory = directory };
        foreach (string arg in args)
        {
            info.ArgumentList.Add(arg);
        }

        using Process process = Process.Start(info) ?? throw new InvalidOperationException("Could not start git.");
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
