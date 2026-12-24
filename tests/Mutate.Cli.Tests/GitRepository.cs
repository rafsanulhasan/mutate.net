using System.Diagnostics;

namespace MutateNet.Cli.Tests;

/// <summary>Makes a folder a git repository, away from the user's own git settings.</summary>
internal static class GitRepository
{
    /// <summary>Commits everything in the folder, as a new repository when it is none yet.</summary>
    public static void Commit(string folder)
    {
        Git(folder, "init", "-q");
        Git(folder, "add", "-A");
        Git(folder, "commit", "-q", "-m", "commit");
    }

    public static void Git(string folder, params string[] arguments)
    {
        using Process git = Process.Start(new ProcessStartInfo("git", ["-c", "user.name=Test", "-c", "user.email=test@example.com", "-c", "core.autocrlf=false", "-c", "commit.gpgsign=false", .. arguments]) { WorkingDirectory = folder, RedirectStandardError = true })!;
        string error = git.StandardError.ReadToEnd();
        git.WaitForExit();
        Assert.True(git.ExitCode == 0, error);
    }
}
