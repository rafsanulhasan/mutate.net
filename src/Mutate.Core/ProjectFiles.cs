using System.IO.Hashing;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MutateNet.Core;

/// <summary>
/// One hash of all files that a project's tests can depend on: its folder, the workspace around it, and the folders that its files
/// name with a path that leads out. Build output, installed packages and caches are left out; what is installed counts by its version.
/// </summary>
public static partial class ProjectFiles
{
    // Larger ones are data; no path is looked for in them.
    private const int MaxTextLength = 1 << 20;

    private static readonly HashSet<string> s_skipped = new(StringComparer.OrdinalIgnoreCase)
    {
        ".git", ".hg", ".svn", ".vs", ".idea", ".vscode", ".mutate", "node_modules", "__pycache__", ".pytest_cache", ".mypy_cache", ".ruff_cache", ".tox", ".nox", ".hypothesis", "htmlcov",
        ".nyc_output", "TestResults", ".gradle", ".stryker-tmp", ".turbo", ".angular", ".eggs",
    };

    private static readonly HashSet<string> s_skippedFiles = new(StringComparer.OrdinalIgnoreCase)
    {
        ".DS_Store", "Thumbs.db", ".coverage", ".phpunit.result.cache", ".eslintcache",
    };

    private static readonly HashSet<string> s_skippedExtensions = new(StringComparer.OrdinalIgnoreCase) { ".log", ".pyc", ".pyo", ".tsbuildinfo", ".trx" };

    // A file that makes a folder the root of several packages, with what it then says.
    private static readonly (string File, string? Text)[] s_workspaces =
    [
        ("Cargo.toml", "[workspace"), ("package.json", "\"workspaces\""), ("pnpm-workspace.yaml", null), ("lerna.json", null), ("go.work", null), ("pom.xml", "<modules>"),
        ("settings.gradle", null), ("settings.gradle.kts", null), ("CMakeLists.txt", "add_subdirectory"), ("uv.lock", null),
    ];

    /// <summary>
    /// The hash for the project in <paramref name="directory"/>, or null when some file cannot be read: what the tests depend on
    /// is not known then.
    /// </summary>
    /// <param name="directory">The project's folder.</param>
    /// <param name="leaveOut">Files and folders that say nothing about the tests: the run's own output and settings.</param>
    public static string? Hash(string directory, IEnumerable<string> leaveOut)
    {
        ArgumentNullException.ThrowIfNull(directory);
        ArgumentNullException.ThrowIfNull(leaveOut);
        StringComparer paths = StringComparer.FromComparison(Platform.PathComparison(OperatingSystem.IsWindows()));
        var skip = new HashSet<string>(leaveOut.Select(p => Path.TrimEndingDirectorySeparator(Path.GetFullPath(p))), paths);
        try
        {
            string root = WorkspaceOf(Path.GetFullPath(directory));
            var found = new SortedDictionary<string, string>(StringComparer.Ordinal);
            var seen = new HashSet<string>(paths);
            var left = new Stack<string>([root]);
            while (left.TryPop(out string? path))
            {
                if (skip.Contains(path) || !seen.Add(path))
                {
                    continue;
                }

                if (Directory.Exists(path))
                {
                    foreach (string entry in Directory.EnumerateFileSystemEntries(path))
                    {
                        // By name first: a process that ends may delete its folder right now.
                        if (!s_skipped.Contains(Path.GetFileName(entry)) && (Directory.Exists(entry) ? !IsSkipped(entry) : !IsSkippedFile(entry)))
                        {
                            left.Push(entry);
                        }
                    }

                    Installed(path, found, root, left);
                }
                else if (File.Exists(path))
                {
                    byte[] bytes = File.ReadAllBytes(path);
                    string? text = bytes.Length > MaxTextLength || bytes.Contains((byte)0) ? null : Encoding.UTF8.GetString(bytes);
                    found[Relative(root, path)] = text is null ? Convert.ToHexStringLower(XxHash128.Hash(bytes)) : ResultCache.HashText(text);
                    foreach (string outside in text is null ? [] : Outside(root, path, text))
                    {
                        left.Push(outside);
                    }
                }
                else if (new FileInfo(path).LinkTarget is not null)
                {
                    // It leads nowhere; anything else was deleted just now.
                    found[Relative(root, path)] = "";
                }
            }

            return ResultCache.HashText(string.Join('\n', found.Select(f => $"{f.Key}\0{f.Value}")));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string Relative(string root, string path) => Path.GetRelativePath(root, path).Replace('\\', '/');

    /// <summary>The outermost folder above the project that makes one workspace of several packages, up to the repository; else the project's own.</summary>
    internal static string WorkspaceOf(string directory)
    {
        string workspace = directory;
        for (string? folder = directory; folder is not null; folder = Path.GetDirectoryName(folder))
        {
            if (folder != directory && s_workspaces.Any(w => Path.Combine(folder, w.File) is var file && File.Exists(file)
                && (w.Text is null || File.ReadAllText(file).Contains(w.Text, StringComparison.Ordinal))))
            {
                workspace = folder;
            }

            if (Path.Exists(Path.Combine(folder, ".git")))
            {
                break;
            }
        }

        return workspace;
    }

    private static bool IsSkippedFile(string file) => s_skippedFiles.Contains(Path.GetFileName(file)) || s_skippedExtensions.Contains(Path.GetExtension(file));

    /// <summary>Build output, caches and installed packages; the folders with common names only where a tool made them.</summary>
    private static bool IsSkipped(string folder)
    {
        string name = Path.GetFileName(folder);
        string parent = Path.GetDirectoryName(folder)!;
        bool Beside(params string[] files) => files.Any(f => File.Exists(Path.Combine(parent, f)));
        return File.Exists(Path.Combine(folder, "CACHEDIR.TAG")) || File.Exists(Path.Combine(folder, "pyvenv.cfg")) || File.Exists(Path.Combine(folder, "CMakeCache.txt"))
            || name.EndsWith(".egg-info", StringComparison.Ordinal)
            || name switch
            {
                "target" => Beside("Cargo.toml", "pom.xml"),
                "build" => Beside("build.gradle", "build.gradle.kts"),
                "vendor" => Beside("composer.json"),
                "coverage" => ((string[])["lcov.info", "lcov-report", "coverage-final.json", "clover.xml", "index.html"]).Any(f => Path.Exists(Path.Combine(folder, f))),
                "bin" or "obj" => Directory.EnumerateFiles(parent, "*.*proj").Any(),
                _ => false,
            };
    }

    /// <summary>The versions of what npm and Composer installed in a folder, which a lock file need not agree with.</summary>
    private static void Installed(string folder, SortedDictionary<string, string> found, string root, Stack<string> left)
    {
        string composer = Path.Combine(folder, "vendor", "composer", "installed.json");
        if (File.Exists(composer))
        {
            found[Relative(root, composer)] = ResultCache.HashText(File.ReadAllText(composer));
        }

        string modules = Path.Combine(folder, "node_modules");
        if (!Directory.Exists(modules))
        {
            return;
        }

        IEnumerable<string> packages = Directory.EnumerateDirectories(modules)
            .SelectMany(d => Path.GetFileName(d).StartsWith('@') ? Directory.EnumerateDirectories(d) : [d])
            .Where(d => !Path.GetFileName(d).StartsWith('.'));
        foreach (string package in packages)
        {
            // npm, yarn and pnpm link a package of the same workspace, or one named by a path: its files count, wherever it is.
            if (Directory.ResolveLinkTarget(package, returnFinalTarget: true) is { } target && !target.FullName.Contains("node_modules", StringComparison.Ordinal))
            {
                left.Push(Path.TrimEndingDirectorySeparator(target.FullName));
            }
            else if (Path.Combine(package, "package.json") is var file && File.Exists(file))
            {
                found[Relative(root, file)] = VersionOf(File.ReadAllBytes(file));
            }
        }
    }

    private static string VersionOf(byte[] package)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(package);
            return document.RootElement.TryGetProperty("version", out JsonElement version) ? version.ToString() : "";
        }
        catch (JsonException)
        {
            return Convert.ToHexStringLower(XxHash128.Hash(package));
        }
    }

    /// <summary>What a file names with a path that leads out of <paramref name="root"/>, as far as it is there.</summary>
    private static IEnumerable<string> Outside(string root, string file, string text)
    {
        string folder = Path.GetDirectoryName(file)!;
        foreach (string written in UpwardPath().Matches(text).Select(m => m.Value).Distinct(StringComparer.Ordinal))
        {
            string path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.Combine(folder, written)));
            string relative = Path.GetRelativePath(root, path);
            // Not a folder that the project itself is in: that is no use of what else is there.
            if (!relative.StartsWith("..", StringComparison.Ordinal) || !Path.GetRelativePath(path, root).StartsWith("..", StringComparison.Ordinal))
            {
                continue;
            }

            if (Path.Exists(path))
            {
                yield return path;
            }
            else if (Path.GetDirectoryName(path) is { } parent && Directory.Exists(parent) && Path.GetRelativePath(parent, root).StartsWith("..", StringComparison.Ordinal))
            {
                // An import may leave out the extension.
                foreach (string match in Directory.EnumerateFiles(parent, Path.GetFileName(path) + ".*"))
                {
                    yield return match;
                }
            }
        }
    }

    [GeneratedRegex(@"(?:\.\.[/\\])+[\w@.\-/\\]*")]
    private static partial Regex UpwardPath();
}
