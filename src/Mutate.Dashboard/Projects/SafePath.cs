namespace MutateNet.Dashboard;

/// <summary>
/// Finds files inside a project's folder and nowhere else. A repository's report can name any file, and what it names is
/// shown to everyone who opens the report, so neither "../" nor a symbolic link may lead out of the folder.
/// </summary>
internal static class SafePath
{
    /// <summary>True when a path is <paramref name="root"/> or below it, by name.</summary>
    public static bool Contains(string root, string path)
    {
        for (string? at = Path.GetFullPath(path); at is not null; at = Path.GetDirectoryName(at))
        {
            if (Same(root, at))
            {
                return true;
            }
        }

        return false;
    }

    // As the system compares names: Windows and macOS do not look at upper and lower case.
    private static bool Same(string root, string path) => Path.GetRelativePath(root, path) == ".";

    /// <summary>The full path of something that exists below <paramref name="root"/> and is not reached through a link; else null.</summary>
    public static string? Find(string root, string path)
    {
        if (path.Contains('\0', StringComparison.Ordinal))
        {
            return null;
        }

        string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path, Path.GetFullPath(root)));
        if (!Contains(root, full) || !Path.Exists(full))
        {
            return null;
        }

        for (string at = full; !Same(root, at); at = Path.GetDirectoryName(at)!)
        {
            if (new FileInfo(at).LinkTarget is not null)
            {
                return null;
            }
        }

        return full;
    }
}
