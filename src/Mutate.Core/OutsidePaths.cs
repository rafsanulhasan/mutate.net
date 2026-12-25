using System.Text.RegularExpressions;

namespace MutateNet.Core;

/// <summary>
/// Keeps a copied project buildable when it uses a folder next to it: a relative path in its project file that leads out of
/// the copied folder would lead somewhere else from the copy, so it becomes an absolute one.
/// </summary>
public static class OutsidePaths
{
    /// <summary>Rewrites one copied project file, if it has such a path.</summary>
    /// <param name="copy">The file to change.</param>
    /// <param name="original">The file it is a copy of.</param>
    /// <param name="root">The folder that was copied.</param>
    /// <param name="pattern">Finds the paths, each in a group named "path"; the group is all that is replaced.</param>
    public static void MakeAbsolute(string copy, string original, string root, Regex pattern)
    {
        ArgumentNullException.ThrowIfNull(pattern);
        string text = File.ReadAllText(copy);
        string folder = Path.GetDirectoryName(Path.GetFullPath(original))!;
        string changed = pattern.Replace(text, match =>
        {
            Group path = match.Groups["path"];
            string full = Path.GetFullPath(Path.Combine(folder, path.Value));
            if (!Path.GetRelativePath(root, full).StartsWith("..", StringComparison.Ordinal))
            {
                return match.Value;
            }

            int at = path.Index - match.Index;
            return string.Concat(match.Value.AsSpan(0, at), full.Replace('\\', '/'), match.Value.AsSpan(at + path.Length));
        });
        if (changed != text)
        {
            File.WriteAllText(copy, changed);
        }
    }
}
