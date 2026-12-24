using MutateNet.Core;

namespace MutateNet.Tree;

/// <summary>Finds the programs that a language's own tools consist of.</summary>
public static class ToolPath
{
    /// <summary>
    /// The full path of a program: what <paramref name="overrideVariable"/> says, else the first one on the PATH; null
    /// when there is none.
    /// </summary>
    /// <param name="program">The name without an extension.</param>
    /// <param name="overrideVariable">The environment variable that points at it, or null.</param>
    /// <param name="variable">Reads an environment variable.</param>
    public static string? Find(string program, string? overrideVariable, Func<string, string?> variable)
    {
        ArgumentNullException.ThrowIfNull(variable);
        if (overrideVariable is not null && variable(overrideVariable) is { Length: > 0 } configured)
        {
            return File.Exists(configured)
                ? Path.GetFullPath(configured)
                : throw new InvalidOperationException($"{overrideVariable} points to {configured}, which does not exist.");
        }

        return (variable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .SelectMany(folder => Names(program, OperatingSystem.IsWindows()).Select(name => Path.Combine(folder.Trim('"'), name)))
            .FirstOrDefault(File.Exists);
    }

    /// <summary>The file names a program can have; on Windows, tools such as Maven are batch files.</summary>
    internal static string[] Names(string program, bool windows) =>
        windows ? [program + ".exe", program + ".cmd", program + ".bat"] : [program];
}
