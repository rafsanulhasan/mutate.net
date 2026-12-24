using System.Text.RegularExpressions;
using MutateNet.Core;

namespace MutateNet.Wasm;

/// <summary>The compiled modules a run is given.</summary>
public static partial class WasmModules
{
    /// <summary>
    /// The files behind a full path that may be a glob (<c>*</c>, <c>?</c>, <c>**</c> for folders). cargo keeps the files
    /// of earlier builds under names that differ in a hash only, so of those the newest is taken.
    /// </summary>
    public static IReadOnlyList<string> Find(string path)
    {
        if (!path.AsSpan().ContainsAny('*', '?'))
        {
            return File.Exists(path) ? [path] : [];
        }

        // The deepest folder without a wildcard.
        string directory = Path.GetDirectoryName(path)!;
        while (directory.AsSpan().ContainsAny('*', '?'))
        {
            directory = Path.GetDirectoryName(directory)!;
        }

        var glob = new Glob(Path.GetRelativePath(directory, path));
        return !Directory.Exists(directory)
            ? []
            : [.. Directory.EnumerateFiles(directory, "*.wasm", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true })
                .Where(file => glob.IsMatch(Path.GetRelativePath(directory, file)))
                .GroupBy(DisplayName, StringComparer.Ordinal)
                .Select(builds => builds.OrderByDescending(File.GetLastWriteTimeUtc).ThenBy(file => file, StringComparer.Ordinal).First())
                .Order(StringComparer.Ordinal)];
    }

    /// <summary>A module's name without the hash cargo adds, so that it stays the same from build to build.</summary>
    internal static string DisplayName(string path) => CargoHash().Replace(Path.GetFileNameWithoutExtension(path), "");

    [GeneratedRegex("-[0-9a-f]{16}$")]
    private static partial Regex CargoHash();
}
