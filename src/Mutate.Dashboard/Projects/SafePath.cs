namespace MutateNet.Dashboard;

/// <summary>
/// Finds files inside a project's folder and nowhere else. A repository's report can name any file, and what it names is
/// shown to everyone who opens the report, so neither "../" nor a symbolic link may lead out of the folder.
/// </summary>
internal static class SafePath
{
    private static readonly StringComparison s_comparison =
        OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    /// <summary>True when a path is <paramref name="root"/> or below it, by name.</summary>
    public static bool Contains(string root, string path)
    {
        root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        return path.Equals(root, s_comparison)
            || path.StartsWith(Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar, s_comparison);
    }

    /// <summary>The full path of something that exists below <paramref name="root"/> and is not reached through a link; else null.</summary>
    public static string? Find(string root, string path)
    {
        if (path.Contains('\0', StringComparison.Ordinal))
        {
            return null;
        }

        root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path, root));
        if (!Contains(root, full) || !Path.Exists(full))
        {
            return null;
        }

        for (string at = full; at.Length > root.Length; at = Path.GetDirectoryName(at)!)
        {
            if (new FileInfo(at).LinkTarget is not null)
            {
                return null;
            }
        }

        return full;
    }
}
