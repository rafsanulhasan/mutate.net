using MutateNet.Core;
using MutateNet.Mtp;

namespace MutateNet.Cli;

/// <summary>
/// The projects a run mutates when it is given more than one: several <c>--project</c> options, <c>"projects"</c> in the
/// config, a glob, a solution together with projects of it, or a test project that references several projects.
/// </summary>
/// <param name="Solution">The solution to run, whole when <paramref name="Projects"/> names no .NET project; or null.</param>
/// <param name="Projects">The project files to mutate, of any language, in the order they were given.</param>
/// <param name="TestProjects">Test projects that were named among the projects: they run, and are not mutated.</param>
internal sealed record ProjectSelection(string? Solution, IReadOnlyList<string> Projects, IReadOnlyList<string> TestProjects)
{
    private static readonly string[] s_skippedFolders = ["bin", "obj", "node_modules", "target", "vendor", "venv", "__pycache__"];

    /// <summary>The C# and F# projects.</summary>
    public IReadOnlyList<string> Dotnet => [.. Projects.Where(CliApp.IsDotnet)];

    /// <summary>Every other project; each is a run of its own.</summary>
    public IReadOnlyList<string> Others => [.. Projects.Where(p => !CliApp.IsDotnet(p))];

    /// <summary>True when it is one run of one project, or of one whole solution.</summary>
    public bool IsSingle => Solution is null ? Projects.Count == 1 : Projects.Count == 0;

    /// <summary>
    /// Reads the projects from the command line or, when it names none, from the config. Null when they name at most one
    /// project or solution, which a run finds by itself; an <paramref name="error"/> then says what is wrong, if anything is.
    /// </summary>
    /// <param name="commandLine">The command line.</param>
    /// <param name="config">The config.</param>
    /// <param name="baseDirectory">The folder the config's paths start from.</param>
    /// <param name="currentDirectory">The folder the command line's paths start from.</param>
    /// <param name="error">Why there is no selection.</param>
    public static ProjectSelection? Read(CommandLine commandLine, MutateConfig config, string baseDirectory, string currentDirectory, out string? error)
    {
        error = null;
        IReadOnlyList<string> given = commandLine.Values("--project");
        string? solution = commandLine.Value("--solution") is { } s ? Path.GetFullPath(s, currentDirectory) : null;
        if (given.Count > 0 || solution is not null)
        {
            return given.Count == 0 || (given.Count == 1 && solution is null && !IsPattern(given[0]) && !ReferencesSeveral(given[0], currentDirectory))
                ? null
                : Resolve(solution, given, currentDirectory, out error);
        }

        if (config.Projects.Count > 0)
        {
            return Resolve(
                config.Solution is { } c ? Path.GetFullPath(c, baseDirectory) : null,
                config.Project is { } one ? [one, .. config.Projects] : config.Projects,
                baseDirectory,
                out error);
        }

        if (config.Project is { } project)
        {
            return IsPattern(project) || ReferencesSeveral(project, baseDirectory) ? Resolve(null, [project], baseDirectory, out error) : null;
        }

        if (config.Solution is null && CliApp.FindSolution(commandLine, config, baseDirectory, currentDirectory) is null)
        {
            // Nothing says what to mutate: what is here, else what the named test projects reference.
            if (CliApp.FindProject(currentDirectory) is { } found)
            {
                return ReferencesSeveral(found, currentDirectory) ? Resolve(null, [found], currentDirectory, out error) : null;
            }

            IReadOnlyList<string> tests = Tests(commandLine, config, baseDirectory, currentDirectory, out error);
            return tests.Count > 0 && error is null ? Resolve(null, tests, currentDirectory, out error) : null;
        }

        return null;
    }

    /// <summary>
    /// The test projects that <c>--test-project</c> or, without it, <c>"testProjects"</c> names; none when neither does.
    /// A glob takes the test projects among the files it matches.
    /// </summary>
    public static IReadOnlyList<string> Tests(CommandLine commandLine, MutateConfig config, string baseDirectory, string currentDirectory, out string? error)
    {
        error = null;
        (IReadOnlyList<string> given, string from) = commandLine.Values("--test-project") is { Count: > 0 } values
            ? (values, currentDirectory)
            : (config.TestProjects, baseDirectory);
        var found = new List<string>();
        foreach (string value in given.Where(g => !g.StartsWith('!')))
        {
            string[] matches = !IsPattern(value) ? [ProjectFile(Path.GetFullPath(value, from)) ?? Path.GetFullPath(value, from)]
                : [.. Match(value, from).Where(p => CliApp.IsDotnet(p) && MutateNet.Mtp.TestProjects.LooksLikeTestProject(p))];
            if (matches.Length == 0)
            {
                error = $"No test project matches '{value}'.";
                return [];
            }

            found.AddRange(matches);
        }

        Func<string, bool> excluded = Excluded(given, from);
        return [.. found.Where(p => !excluded(p)).Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>True when the value is a glob or excludes one, not a path.</summary>
    internal static bool IsPattern(string value) => value.StartsWith('!') || value.Contains('*') || value.Contains('?');

    private static ProjectSelection? Resolve(string? solution, IReadOnlyList<string> given, string from, out string? error)
    {
        error = null;
        Func<string, bool> excluded = Excluded(given, from);
        var projects = new List<string>();
        var tests = new List<string>();
        bool onlyTestsMatched = false;
        foreach (string value in given.Where(g => !g.StartsWith('!')))
        {
            if (IsPattern(value))
            {
                string[] matches = [.. Match(value, from)];
                if (matches.Length == 0)
                {
                    error = $"No project matches '{value}'.";
                    return null;
                }

                // The test projects a glob happens to match run when they reference one of the projects, as always.
                string[] mutated = [.. matches.Where(p => !IsTest(p))];
                onlyTestsMatched |= mutated.Length == 0;
                projects.AddRange(mutated);
                continue;
            }

            string path = Path.GetFullPath(value, from);
            if (SolutionFile.IsSolution(path))
            {
                if (solution is not null && !string.Equals(solution, path, StringComparison.OrdinalIgnoreCase))
                {
                    error = $"Give one solution, not both {Path.GetFileName(solution)} and {Path.GetFileName(path)}.";
                    return null;
                }

                solution = path;
                continue;
            }

            if (ProjectFile(path) is not { } project)
            {
                error = Directory.Exists(path) ? $"No single project in {path}." : $"Project not found: {path}";
                return null;
            }

            if (!IsTest(project))
            {
                projects.Add(project);
                continue;
            }

            // A test project stands for the projects it tests.
            string[] referenced = [.. MutateNet.Mtp.TestProjects.References(project).Where(r => !IsTest(r))];
            if (referenced.Length == 0)
            {
                error = $"{Path.GetFileName(project)} is a test project that references no project to mutate.";
                return null;
            }

            tests.Add(project);
            projects.AddRange(referenced);
        }

        projects = [.. projects.Where(p => !excluded(p)).Distinct(StringComparer.OrdinalIgnoreCase)];
        if (projects.Count == 0 && solution is null)
        {
            error = onlyTestsMatched ? "The projects given are all test projects. Name the projects to mutate." : "The projects given are all excluded.";
            return null;
        }

        return new ProjectSelection(solution, projects, [.. tests.Distinct(StringComparer.OrdinalIgnoreCase)]);
    }

    private static bool IsTest(string project) => CliApp.IsDotnet(project) && MutateNet.Mtp.TestProjects.LooksLikeTestProject(project);

    private static bool ReferencesSeveral(string value, string from) =>
        ProjectFile(Path.GetFullPath(value, from)) is { } project
        && CliApp.IsDotnet(project)
        && MutateNet.Mtp.TestProjects.IsTestProject(project)
        && MutateNet.Mtp.TestProjects.References(project).Count(r => !IsTest(r)) > 1;

    /// <summary>The project file a path names: itself, or the one in the folder.</summary>
    private static string? ProjectFile(string path) =>
        File.Exists(path) ? path : Directory.Exists(path) ? CliApp.FindProject(path) : null;

    /// <summary>The project files a glob matches: by their own path, or as the project of a folder it matches.</summary>
    private static SortedSet<string> Match(string pattern, string from)
    {
        // The folders before the first wildcard are where to look.
        string[] parts = pattern.Replace('\\', '/').Split('/');
        int wild = Array.FindIndex(parts, IsPattern);
        string prefix = string.Concat(parts.Take(wild).Select(p => p + "/"));
        string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(prefix, from));
        string rest = string.Join('/', parts.Skip(wild)).TrimEnd('/');
        if (!Directory.Exists(root))
        {
            return [];
        }

        var glob = new Glob(rest);
        var found = new SortedSet<string>(StringComparer.Ordinal);
        foreach (string folder in Folders(root))
        {
            if (folder != root && glob.IsMatch(Path.GetRelativePath(root, folder)) && CliApp.FindProject(folder) is { } project)
            {
                found.Add(project);
            }

            foreach (string file in Directory.EnumerateFiles(folder).Where(f => InstalledComponents.IsProject(f) && glob.IsMatch(Path.GetRelativePath(root, f))))
            {
                found.Add(file);
            }
        }

        return found;
    }

    private static IEnumerable<string> Folders(string root)
    {
        yield return root;
        foreach (string child in Directory.EnumerateDirectories(root, "*", new EnumerationOptions { IgnoreInaccessible = true }))
        {
            string name = Path.GetFileName(child);
            if (name.StartsWith('.') || s_skippedFolders.Contains(name, StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            foreach (string folder in Folders(child))
            {
                yield return folder;
            }
        }
    }

    /// <summary>What the values with a leading <c>!</c> leave out: by relative path, folder, file name or name.</summary>
    private static Func<string, bool> Excluded(IEnumerable<string> given, string from)
    {
        Glob[] globs = [.. given.Where(g => g.StartsWith('!')).Select(g => new Glob(g[1..].TrimEnd('/', '\\')))];
        return project =>
        {
            string relative = Path.GetRelativePath(from, project);
            string[] forms = [relative, Path.GetDirectoryName(relative) ?? "", Path.GetFileName(project), Path.GetFileNameWithoutExtension(project)];
            return globs.Any(g => forms.Any(g.IsMatch));
        };
    }
}
