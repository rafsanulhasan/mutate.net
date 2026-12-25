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

    /// <summary>Every project of a solution.</summary>
    public static ProjectSelection Whole(string solution) => new(solution, Array.Empty<string>(), Array.Empty<string>());

    /// <summary>The folder of the solution, or of the first C# or F# project when there is none.</summary>
    public string Folder => Path.GetDirectoryName(Solution ?? Dotnet[0])!;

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
    /// <param name="language">The component to look for in a folder that has projects in several languages.</param>
    public static ProjectSelection? Read(CommandLine commandLine, MutateConfig config, string baseDirectory, string currentDirectory, out string? error, string? language = null)
    {
        error = null;
        IReadOnlyList<string> given = commandLine.Values("--project");
        string? solution = commandLine.Value("--solution") is { } s ? Path.GetFullPath(s, currentDirectory) : null;
        if (given.Count > 0 || solution is not null)
        {
            return given.Count == 0 || (given.Count == 1 && solution is null && !IsPattern(given[0]) && !ReferencesSeveral(Path.GetFullPath(given[0], currentDirectory)))
                ? null
                : Resolve(solution, given, currentDirectory, out error, language);
        }

        if (config.Projects.Count > 0)
        {
            return Resolve(
                config.Solution is { } c ? Path.GetFullPath(c, baseDirectory) : null,
                config.Project is { } one ? [one, .. config.Projects] : config.Projects,
                baseDirectory,
                out error, language);
        }

        if (config.Project is { } project)
        {
            return IsPattern(project) || ReferencesSeveral(Path.GetFullPath(project, baseDirectory)) ? Resolve(null, [project], baseDirectory, out error, language) : null;
        }

        if (CliApp.FindSolution(commandLine, config, baseDirectory, currentDirectory, language) is null)
        {
            // Nothing says what to mutate: what is here, else what the named test projects reference.
            if (CliApp.FindProject(currentDirectory, language) is { } found)
            {
                return ReferencesSeveral(found) ? Resolve(null, [found], currentDirectory, out error, language) : null;
            }

            IReadOnlyList<string> tests = Tests(commandLine, config, baseDirectory, currentDirectory, out error);
            return tests.Count > 0 && error is null ? Resolve(null, tests, currentDirectory, out error, language) : null;
        }

        return null;
    }

    /// <summary>
    /// The projects the settings name for all languages and for each. What a language's own part names takes the place of
    /// its projects at the top level, and the other languages keep theirs.
    /// </summary>
    public static ProjectSelection? ReadSettings(ConfigFiles files, out string? error)
    {
        string[] own = [.. files.LanguagesWithTargets];
        string? solution = null;
        var projects = new List<string>();
        var tests = new List<string>();
        MutateConfig shared = files.ConfigFor(null);
        error = null;
        if (shared.Solution is not null || shared.Project is not null || shared.Projects.Count > 0)
        {
            if (Named(shared, files.BaseDirectory, null, out error) is not { } all)
            {
                return null;
            }

            solution = own.Contains("csharp") ? null : all.Solution;
            projects.AddRange(all.Projects.Where(p => !own.Contains(InstalledComponents.ForProject(p))));
            tests.AddRange(all.TestProjects);
        }

        foreach (string language in own)
        {
            if (Named(files.ConfigFor(language), files.BaseDirectory, language, out error) is not { } all)
            {
                return null;
            }

            string[] mine = [.. all.Projects.Where(p => InstalledComponents.ForProject(p) == language)];
            if (mine.Length == 0 && all.Solution is null)
            {
                error = $"{files.Names}: the settings for {ConfigFiles.NameOf(language)} name no {ConfigFiles.NameOf(language)} project.";
                return null;
            }

            if (language == "fsharp" && solution is not null && projects.All(p => !CliApp.IsDotnet(p)))
            {
                // F# has projects of its own, so the solution is there for its C# projects.
                IReadOnlyList<string> listed = Listed(solution);
                projects.AddRange(listed.Where(p => InstalledComponents.ForProject(p) == "csharp"));
                solution = mine.All(p => listed.Contains(p, StringComparer.OrdinalIgnoreCase)) ? solution : null;
            }

            solution ??= all.Solution;
            projects.AddRange(mine);
            tests.AddRange(all.TestProjects);
        }

        return new ProjectSelection(solution, [.. projects.Distinct(StringComparer.OrdinalIgnoreCase)], [.. tests.Distinct(StringComparer.OrdinalIgnoreCase)]);
    }

    /// <summary>The components of the projects' languages; a whole solution counts as C#.</summary>
    public IEnumerable<string> Components =>
        (Solution is not null && Dotnet.Count == 0 ? ["csharp"] : (string[])[]).Concat(Projects.Select(InstalledComponents.ForProject)).Distinct();

    /// <summary>The projects of one language, those of the solution too; null when there are none.</summary>
    public ProjectSelection? Only(string language)
    {
        bool dotnet = language is "csharp" or "fsharp";
        IReadOnlyList<string>? listed = dotnet && Solution is not null && Dotnet.Count == 0 ? Listed(Solution) : null;
        string[] mine = [.. (listed ?? Projects).Where(p => InstalledComponents.ForProject(p) == language)];
        if (mine.Length == listed?.Count && (language == "csharp" || mine.Length > 0))
        {
            // The whole solution; one that lists nothing is left to the run, which says why.
            mine = [];
        }
        else if (mine.Length == 0)
        {
            return null;
        }

        return dotnet ? new ProjectSelection(Solution, mine, TestProjects) : new ProjectSelection(null, mine, []);
    }

    private static ProjectSelection? Named(MutateConfig config, string baseDirectory, string? language, out string? error) =>
        Resolve(
            config.Solution is { } solution ? Path.GetFullPath(solution, baseDirectory) : null,
            config.Project is { } project ? [project, .. config.Projects] : config.Projects,
            baseDirectory,
            out error,
            language);

    /// <summary>The C# and F# projects of a solution that are not test projects; none when it cannot be read, which the run then says.</summary>
    private static IReadOnlyList<string> Listed(string solution)
    {
        try
        {
            return [.. SolutionFile.ReadProjects(solution).Where(p => CliApp.IsDotnet(p) && File.Exists(p) && !IsTest(p))];
        }
        catch (Exception ex) when (ex is System.Xml.XmlException or IOException or UnauthorizedAccessException)
        {
            return [];
        }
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

    private static ProjectSelection? Resolve(string? solution, IReadOnlyList<string> given, string from, out string? error, string? language)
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

            if (ProjectFile(path, language) is not { } project)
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

    private static bool ReferencesSeveral(string path) =>
        ProjectFile(path) is { } project
        && CliApp.IsDotnet(project)
        && MutateNet.Mtp.TestProjects.IsTestProject(project)
        && MutateNet.Mtp.TestProjects.References(project).Count(r => !IsTest(r)) > 1;

    /// <summary>The project file a path names: itself, or the one in the folder.</summary>
    private static string? ProjectFile(string path, string? language = null) =>
        File.Exists(path) ? path : Directory.Exists(path) ? CliApp.FindProject(path, language) ?? CliApp.FindProject(path) : null;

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

        // The options leave out hidden folders, and those that this user may not read.
        foreach (string folder in Directory.EnumerateDirectories(root, "*", new EnumerationOptions()).Where(d => !IsSkipped(Path.GetFileName(d))).SelectMany(Folders))
        {
            yield return folder;
        }
    }

    private static bool IsSkipped(string folder) => folder.StartsWith('.') || s_skippedFolders.Contains(folder, StringComparer.OrdinalIgnoreCase);

    /// <summary>What the values with a leading <c>!</c> leave out: by relative path, folder, file name or name.</summary>
    private static Func<string, bool> Excluded(IEnumerable<string> given, string from)
    {
        Glob[] globs = [.. given.Where(g => g.StartsWith('!')).Select(g => new Glob(g[1..].TrimEnd('/', '\\')))];
        return project =>
        {
            string relative = Path.GetRelativePath(from, project);
            string[] forms = [relative, Path.GetDirectoryName(relative)!, Path.GetFileName(project), Path.GetFileNameWithoutExtension(project)];
            return globs.Any(g => forms.Any(g.IsMatch));
        };
    }
}
