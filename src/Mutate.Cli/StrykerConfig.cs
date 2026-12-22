using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using MutateNet.Core;
using MutateNet.CSharp;
using MutateNet.Mtp;

namespace MutateNet.Cli;

/// <summary>
/// Reads a Stryker.NET <c>stryker-config.json</c> and turns it into a <see cref="MutateConfig"/>, so a project that
/// already runs Stryker.NET can switch without rewriting its settings. The config's paths are read the way Stryker.NET
/// reads them, from its base path (the folder <c>dotnet stryker</c> runs in), and written relative to the mutate.json.
/// </summary>
public static class StrykerConfig
{
    /// <summary>The Stryker.NET config file name, looked up in the working directory.</summary>
    public const string FileName = "stryker-config.json";

    /// <summary>
    /// True when the file is a Stryker.NET config rather than a mutate.json: its name starts with "stryker", or its
    /// top-level object has a "stryker-config" property (focused configs are often named after what they cover).
    /// </summary>
    public static async Task<bool> IsStrykerConfigAsync(string path, CancellationToken cancellationToken)
    {
        if (Path.GetFileName(path).StartsWith("stryker", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        try
        {
            await using FileStream stream = File.OpenRead(path);
            using JsonDocument document = await JsonDocument.ParseAsync(stream, s_documentOptions, cancellationToken).ConfigureAwait(false);
            return TryGet(document.RootElement, "stryker-config", out _);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>
    /// The mutate.json name for a Stryker config: stryker-config.json becomes mutate.json, and a focused
    /// stryker-config.orders.json (or stryker-orders.json, or orders.json) becomes mutate.orders.json.
    /// </summary>
    public static string TargetFileName(string strykerPath)
    {
        string name = Path.GetFileNameWithoutExtension(strykerPath);
        foreach (string prefix in (string[])["stryker-config", "stryker_config", "strykerconfig", "stryker"])
        {
            if (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                name = name[prefix.Length..];
                break;
            }
        }

        name = name.Trim('-', '.', '_', ' ');
        return name.Length == 0 ? MutateConfig.FileName : $"mutate.{name}.json";
    }

    private static readonly JsonDocumentOptions s_documentOptions = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    /// <summary>The converted config and a note for every setting that changed meaning or was dropped.</summary>
    public sealed record ImportResult(MutateConfig Config, IReadOnlyList<string> Notes);

    /// <summary>
    /// Reads and converts a stryker-config.json. Stryker.NET resolves the relative paths in its config (project,
    /// test-projects, solution) from its base path, the folder <c>dotnet stryker</c> runs in, not from the config file's
    /// folder: <paramref name="basePath"/> is that folder (default: the Stryker file's folder, where it usually runs).
    /// Paths in the result are relative to <paramref name="targetDirectory"/>, the folder the mutate.json is written to
    /// or resolved from (default: the Stryker file's folder).
    /// </summary>
    public static async Task<ImportResult> ImportAsync(string path, CancellationToken cancellationToken, string? targetDirectory = null, string? basePath = null)
    {
        string fullPath = Path.GetFullPath(path);
        if (!fullPath.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"{Path.GetFileName(path)}: only the JSON form of the Stryker config can be read. Convert the YAML file to stryker-config.json first.");
        }

        await using FileStream stream = File.OpenRead(fullPath);
        using JsonDocument document = await JsonDocument.ParseAsync(stream, s_documentOptions, cancellationToken).ConfigureAwait(false);
        string configDirectory = Path.GetDirectoryName(fullPath)!;
        string baseDirectory = basePath is null ? configDirectory : Path.GetFullPath(basePath);
        if (!Directory.Exists(baseDirectory))
        {
            throw new InvalidOperationException($"The base path {baseDirectory} does not exist.");
        }

        return Import(document.RootElement, baseDirectory, targetDirectory is null ? configDirectory : Path.GetFullPath(targetDirectory));
    }

    /// <summary>
    /// Converts a parsed stryker-config.json whose paths are relative to <paramref name="baseDirectory"/>, Stryker's
    /// base path (the folder it runs in); the result's paths are relative to <paramref name="targetDirectory"/>
    /// (default: the same folder).
    /// </summary>
    public static ImportResult Import(JsonElement root, string baseDirectory, string? targetDirectory = null)
    {
        baseDirectory = Path.GetFullPath(baseDirectory);
        string target = Path.GetFullPath(targetDirectory ?? baseDirectory);
        var notes = new List<string>();
        var config = new MutateConfig
        {
            Schema = "https://raw.githubusercontent.com/rafsanulhasan/mutate.net/main/schema/mutate.schema.json",
        };

        // Stryker nests everything under "stryker-config"; accept a bare object too.
        JsonElement settings = root.ValueKind == JsonValueKind.Object && TryGet(root, "stryker-config", out JsonElement nested) ? nested : root;
        if (settings.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidOperationException("The Stryker config has no \"stryker-config\" object.");
        }

        // Solution: a path from the base path, or (Stryker's default) the one .sln/.slnx in the base path. Stryker runs
        // in solution mode, mutating every project, when the solution sits in the base path and no test project is set.
        string? solutionName = String(settings, "solution");
        string? solution = null;
        if (solutionName is not null)
        {
            solution = FullPath(baseDirectory, solutionName);
            if (!File.Exists(solution))
            {
                notes.Add($"solution: {solutionName} was not found from {baseDirectory}, where Stryker resolves it. Dropped.");
                solution = null;
            }
        }
        else if (SolutionFiles(baseDirectory) is [string only])
        {
            solution = only;
        }

        // Test projects: listed (each a .csproj, or a folder with one, from the base path), or (Stryker's default) the
        // one project in the base path.
        List<string> testProjects = Strings(settings, "test-projects");
        if (testProjects.Count == 0 && TryGet(settings, "test-project", out JsonElement single) && single.ValueKind == JsonValueKind.String)
        {
            testProjects.Add(single.GetString()!);
        }

        var testProjectPaths = new List<string>();
        foreach (string testProject in testProjects)
        {
            if (ResolveProjectFile(baseDirectory, testProject) is { } resolved)
            {
                testProjectPaths.Add(resolved);
            }
            else
            {
                notes.Add($"test-projects: {testProject} was not found from {baseDirectory}, where Stryker resolves it; check the path in mutate.json.");
            }
        }

        string? baseProject = ProjectFiles(baseDirectory) is [string here] ? here : null;
        bool solutionMode = testProjects.Count == 0 && solution is not null
            && string.Equals(Path.GetDirectoryName(solution), baseDirectory, StringComparison.OrdinalIgnoreCase);
        if (testProjects.Count == 0 && baseProject is not null && TestProjects.IsTestProject(baseProject))
        {
            testProjectPaths.Add(baseProject);
        }

        config.TestProjects = [.. testProjectPaths.Distinct(StringComparer.OrdinalIgnoreCase).Select(p => Relative(target, p))];

        // Project under test. Stryker's "project" is a name filter, not a path: the project whose path contains it,
        // among the test projects' references (or the solution's projects in solution mode).
        HashSet<string> referenced = new(testProjectPaths.SelectMany(TestProjects.References), StringComparer.OrdinalIgnoreCase);
        string? projectName = String(settings, "project") ?? String(settings, "project-file");
        if (projectName is not null)
        {
            if (FindProject(projectName, referenced, solution, baseDirectory, out IReadOnlyList<string> candidates) is { } match)
            {
                config.Project = Relative(target, match);
            }
            else if (candidates.Count > 1)
            {
                notes.Add($"project: {projectName} matches {candidates.Count} projects ({string.Join(", ", candidates.Select(c => Relative(target, c)))}); set \"project\" in mutate.json to the one to mutate.");
            }
            else
            {
                notes.Add($"project: {projectName} is not referenced by the test projects and was not found from {baseDirectory}; set \"project\" in mutate.json.");
            }
        }
        else if (testProjects.Count > 0 && baseProject is not null && !testProjectPaths.Contains(baseProject, StringComparer.OrdinalIgnoreCase))
        {
            // Stryker's convention: with test projects listed and no project named, the project in the base path is mutated.
            config.Project = Relative(target, baseProject);
        }
        else if (testProjects.Count == 0 && baseProject is not null && !TestProjects.IsTestProject(baseProject))
        {
            // Run from the project's own folder: mutate.net finds its test projects.
            config.Project = Relative(target, baseProject);
        }
        else if (referenced.Count == 1)
        {
            config.Project = Relative(target, referenced.First());
        }
        else if (referenced.Count > 1)
        {
            notes.Add($"project: the test projects reference {referenced.Count} projects; set \"project\" in mutate.json to the one to mutate.");
        }
        else if (solutionMode)
        {
            notes.Add($"solution: Stryker mutates every project of {Path.GetFileName(solution)} from here; mutate.net mutates one project. Set \"project\" in mutate.json, or convert one config per project.");
        }

        // Globs: the same syntax and the same base (the project's folder). Stryker's {from..to} line spans are not supported.
        foreach (string glob in Strings(settings, "mutate"))
        {
            int span = glob.IndexOf('{', StringComparison.Ordinal);
            if (span > 0 && glob.EndsWith('}') && glob.Contains("..", StringComparison.Ordinal))
            {
                config.Mutate.Add(glob[..span]);
                notes.Add($"mutate: line spans are not supported; {glob} became {glob[..span]} (the whole file).");
            }
            else
            {
                config.Mutate.Add(ProjectRelativeGlob(glob, config.Project is null ? null : FullPath(target, config.Project)));
            }
        }

        // Mutators.
        foreach (string ignored in Strings(settings, "ignore-mutations"))
        {
            IReadOnlyList<string> patterns = MapMutator(ignored);
            if (patterns.Count == 0)
            {
                notes.Add($"ignore-mutations: {ignored} has no mutate.net counterpart and was dropped.");
            }

            foreach (string pattern in patterns.Where(p => !config.ExcludeMutators.Contains(p)))
            {
                config.ExcludeMutators.Add(pattern);
            }
        }

        // Stryker's mutation levels map one to one.
        if (String(settings, "mutation-level") is { } mutationLevel)
        {
            if (MutationLevels.Parse(mutationLevel) is { } level)
            {
                config.MutationLevel = level.ToString();
            }
            else
            {
                notes.Add($"mutation-level: '{mutationLevel}' is not Basic, Standard, Advanced or Complete and was dropped.");
            }
        }

        // Reporters.
        var dropped = new List<string>();
        foreach (string reporter in Strings(settings, "reporters"))
        {
            string name = reporter.ToLowerInvariant();
            switch (name)
            {
                case "html" or "json" or "markdown":
                    // Stryker's json reporter writes the mutation-testing-report-schema file: that is the stryker
                    // reporter here; mutate.net's own json report comes too.
                    foreach (string mapped in name == "json" ? (string[])["json", "stryker"] : [name])
                    {
                        if (!config.Reporters.Contains(mapped))
                        {
                            config.Reporters.Add(mapped);
                        }
                    }

                    break;
                case "all":
                    config.Reporters = ["json", "html", "markdown", "stryker"];
                    break;
                case "progress" or "dots" or "cleartext" or "cleartexttree":
                    // Console output: mutate.net always prints its own summary.
                    break;
                default:
                    dropped.Add(reporter);
                    break;
            }
        }

        if (dropped.Count > 0)
        {
            notes.Add($"reporters: {string.Join(", ", dropped)} not supported (mutate.net writes json, html, markdown and stryker).");
        }

        // Numbers and build settings.
        if (Int(settings, "concurrency") is int concurrency)
        {
            config.Concurrency = concurrency;
        }

        if (Int(settings, "additional-timeout") is int timeout)
        {
            config.TimeoutMs = timeout;
        }

        if (String(settings, "configuration") is { } configuration)
        {
            config.MSBuildProperties["Configuration"] = configuration;
        }

        if (String(settings, "target-framework") is { } framework)
        {
            config.MSBuildProperties["TargetFramework"] = framework;
        }

        // Thresholds: the same three numbers; break-at (the command-line name) is taken as thresholds.break.
        if (TryGet(settings, "thresholds", out JsonElement thresholds) && thresholds.ValueKind == JsonValueKind.Object)
        {
            config.Thresholds = new ThresholdsConfig
            {
                High = Number(thresholds, "high"),
                Low = Number(thresholds, "low"),
                Break = Number(thresholds, "break"),
            };
        }

        if (Number(settings, "break-at") is double breakAt)
        {
            config.Thresholds ??= new ThresholdsConfig();
            config.Thresholds.Break = breakAt;
        }

        // Incremental runs: since.target (or since: true, which compares with master in Stryker).
        if (TryGet(settings, "since", out JsonElement since))
        {
            if (since.ValueKind == JsonValueKind.True)
            {
                config.Since = "master";
            }
            else if (since.ValueKind == JsonValueKind.Object && !(TryGet(since, "enabled", out JsonElement enabled) && enabled.ValueKind == JsonValueKind.False))
            {
                config.Since = String(since, "target") ?? "master";
                if (Strings(since, "ignore-changes-in").Count > 0)
                {
                    notes.Add("since.ignore-changes-in is not supported and was dropped.");
                }
            }
        }

        // The same filter syntax; mutate.net evaluates it itself, so it works for every MTP framework.
        if (String(settings, "test-case-filter") is { Length: > 0 } testFilter)
        {
            config.TestFilter = testFilter;
            if (!TestFilter.TryParse(testFilter, out _, out string? filterError))
            {
                notes.Add($"test-case-filter: {filterError} Fix testFilter in mutate.json.");
            }
        }

        // Stryker.NET's baseline (--with-baseline) keeps a report per branch to reuse; mutate.net's incremental file does that job.
        if (TryGet(settings, "baseline", out JsonElement baseline)
            && (baseline.ValueKind == JsonValueKind.True
                || (baseline.ValueKind == JsonValueKind.Object && !(TryGet(baseline, "enabled", out JsonElement baselineEnabled) && baselineEnabled.ValueKind == JsonValueKind.False))))
        {
            config.Incremental = true;
            notes.Add("baseline: mapped to incremental (one mutate-incremental.json; keep it per branch with a CI cache or commit it). Its provider settings were dropped.");
        }

        // Settings that mutate.net does differently or not at all.
        foreach ((string key, string note) in s_unsupported)
        {
            if (TryGet(settings, key, out _))
            {
                notes.Add($"{key}: {note}");
            }
        }

        return new ImportResult(config, notes);
    }

    private static readonly (string Key, string Note)[] s_unsupported =
    [
        ("solution", "not needed to mutate one project; to mutate every project of a solution, set \"solution\" in mutate.json or pass --solution. Dropped."),
        ("coverage-analysis", "mutate.net always records per-test coverage. Dropped."),
        ("ignore-methods", "not supported yet; use exclude-mutators or // mutate-disable-next-line comments. Dropped."),
        ("disable-bail", "mutate.net stops at the first failing test. Dropped."),
        ("disable-mix-mutants", "mutate.net always tests one mutant per run. Dropped."),
        ("dashboard-url", "the Stryker dashboard is not supported; mutate.net has its own (dashboard.baseUrl, see docs/dashboard.md). Dropped."),
        ("project-info", "the Stryker dashboard is not supported; set dashboard.project and dashboard.version for mutate.net's own. Dropped."),
        ("language-version", "the project's own LangVersion is used. Dropped."),
        ("msbuild-path", "the dotnet SDK's MSBuild is used. Dropped."),
        ("verbosity", "Dropped."),
        ("log-to-file", "Dropped."),
        ("break-on-initial-test-failure", "mutate.net always stops when the tests fail before mutation. Dropped."),
    ];

    // Stryker.NET mutator names (enum names or display names, any case) and the mutate.net ids or groups they cover.
    private static readonly Dictionary<string, string[]> s_mutators = new(StringComparer.Ordinal)
    {
        ["statement"] = ["statement.*"],
        ["arithmetic"] = ["arith.*"],
        ["block"] = ["block.*"],
        ["equality"] =
        [
            "eq.*", "rel.*", "pattern.negate", "pattern.remove-not", "pattern.lt-to-le", "pattern.lt-to-ge", "pattern.le-to-lt",
            "pattern.le-to-gt", "pattern.gt-to-ge", "pattern.gt-to-le", "pattern.ge-to-gt", "pattern.ge-to-lt",
        ],
        ["boolean"] = ["bool.*"],
        ["logical"] = ["logic.*", "pattern.or-to-and", "pattern.and-to-or"],
        ["assignment"] = ["assign.*"],
        ["unary"] = ["unary.remove-negate", "unary.plus-to-minus", "unary.remove-bitwise-not"],
        ["update"] = ["unary.postdec-to-postinc", "unary.postinc-to-postdec", "unary.predec-to-preinc", "unary.preinc-to-predec"],
        ["checked"] = ["checked.*"],
        ["linq"] = ["linq.*"],
        ["string"] =
        [
            "string.to-empty", "string.empty-to-filled", "string.empty-field-to-filled", "string.interpolated-to-empty",
            "string.isnullor-to-null-check", "string.isnullorempty-to-empty-check", "string.isnullorwhitespace-to-isnullorempty",
            "string.isnullorwhitespace-to-blank-check",
        ],
        ["stringmethod"] = ["@stringmethods"],
        ["bitwise"] = ["bit.*"],
        ["initializer"] = ["initializer.*"],
        ["arraycreation"] = ["initializer.array-to-empty"],
        ["collectionexpression"] = ["initializer.collection-expression-to-empty", "initializer.empty-collection-expression-to-default"],
        ["regex"] = ["regex.*"],
        ["nullcoalescing"] = ["null.*", "assign.coalesce-to-plain"],
        ["math"] = ["math.*"],
        ["conditional"] = ["conditional.*"],
        ["negateconditional"] = ["conditional.negate"],
    };

    /// <summary>Maps one ignore-mutations entry to mutate.net exclude patterns; empty when there is no counterpart.</summary>
    public static IReadOnlyList<string> MapMutator(string strykerName)
    {
        // "linq.FirstOrDefault": one LINQ method.
        int dot = strykerName.IndexOf('.', StringComparison.Ordinal);
        if (dot > 0 && Normalize(strykerName[..dot]) == "linq")
        {
            string method = strykerName[(dot + 1)..].Trim().ToLowerInvariant();
            return [.. MutationEngine.Mutators
                .Select(m => m.Id)
                .Where(id => id.StartsWith($"linq.{method}-to-", StringComparison.Ordinal) || id == $"linq.remove-{method}")];
        }

        string key = Normalize(strykerName);
        foreach (string suffix in (string[])["operators", "operator", "mutators", "mutator", "mutations", "mutation", "expressions", "expression", "literals", "literal", "statements", "methods", "method"])
        {
            if (key.Length > suffix.Length && key.EndsWith(suffix, StringComparison.Ordinal) && !s_mutators.ContainsKey(key))
            {
                key = key[..^suffix.Length];
            }
        }

        // A few display names that do not reduce to the enum name.
        key = key switch
        {
            "removestatement" or "removestatements" => "statement",
            "unaryoperators" or "negate" => "unary",
            "updateoperator" or "increment" or "decrement" => "update",
            "nullcoalescingexpression" or "nullcoalescing" => "nullcoalescing",
            "stringmethod" or "stringmethods" => "stringmethod",
            "collectionexpressions" => "collectionexpression",
            "bitwiseoperators" => "bitwise",
            _ => key,
        };
        if (!s_mutators.TryGetValue(key, out string[]? patterns))
        {
            return [];
        }

        if (patterns is ["@stringmethods"])
        {
            string[] literals = s_mutators["string"];
            return [.. MutationEngine.Mutators.Select(m => m.Id).Where(id => id.StartsWith("string.", StringComparison.Ordinal) && !literals.Contains(id))];
        }

        return patterns;
    }

    private static string Normalize(string name) =>
        new([.. name.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant)]);

    private static bool TryGet(JsonElement element, string name, out JsonElement value)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (JsonProperty property in element.EnumerateObject())
            {
                if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    value = property.Value;
                    return true;
                }
            }
        }

        value = default;
        return false;
    }

    private static string? String(JsonElement element, string name) =>
        TryGet(element, name, out JsonElement value) && value.ValueKind == JsonValueKind.String && value.GetString() is { Length: > 0 } s ? s : null;

    private static int? Int(JsonElement element, string name) =>
        !TryGet(element, name, out JsonElement value) ? null
        : value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int n) ? n
        : value.ValueKind == JsonValueKind.String && int.TryParse(value.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed) ? parsed
        : null;

    private static double? Number(JsonElement element, string name) =>
        !TryGet(element, name, out JsonElement value) ? null
        : value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out double n) ? n
        : value.ValueKind == JsonValueKind.String && double.TryParse(value.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed) ? parsed
        : null;

    private static List<string> Strings(JsonElement element, string name)
    {
        if (!TryGet(element, name, out JsonElement value))
        {
            return [];
        }

        return value.ValueKind switch
        {
            JsonValueKind.String => [value.GetString()!],
            JsonValueKind.Array => [.. value.EnumerateArray().Where(v => v.ValueKind == JsonValueKind.String).Select(v => v.GetString()!).Where(s => s.Length > 0)],
            _ => [],
        };
    }

    private static string FullPath(string baseDirectory, string path) =>
        Path.GetFullPath(Path.Combine(baseDirectory, path.Replace('\\', Path.DirectorySeparatorChar)));

    // Stryker's FindProjectFile: a project file, or a folder with exactly one .csproj/.fsproj.
    private static string? ResolveProjectFile(string baseDirectory, string path)
    {
        string full = FullPath(baseDirectory, path);
        if (File.Exists(full))
        {
            return full;
        }

        return Directory.Exists(full) && ProjectFiles(full) is [string only] ? only : null;
    }

    private static string[] ProjectFiles(string directory) =>
        Directory.Exists(directory)
            ? [.. Directory.GetFiles(directory, "*.*proj").Where(f => f.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".fsproj", StringComparison.OrdinalIgnoreCase))]
            : [];

    private static string[] SolutionFiles(string directory) =>
        [.. Directory.GetFiles(directory, "*.sln*").Where(f => f.EndsWith(".sln", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".slnx", StringComparison.OrdinalIgnoreCase))];

    private static readonly string[] s_skippedDirectories = ["bin", "obj", "node_modules", ".git", ".vs", ".mutate", "StrykerOutput"];

    /// <summary>
    /// Finds Stryker's "project": the project whose path contains the name (Stryker's own match), first among the test
    /// projects' references, then among the solution's projects, then as a path from the base path, then under the
    /// base path. Among several matches, the one named exactly wins.
    /// </summary>
    private static string? FindProject(string name, IReadOnlyCollection<string> referenced, string? solution, string baseDirectory, out IReadOnlyList<string> candidates)
    {
        candidates = [];
        foreach (IEnumerable<string> source in ProjectSources(referenced, solution, baseDirectory))
        {
            List<string> matches = [.. source.Where(p => ContainsName(Relative(baseDirectory, p), name) || PathEndsWith(p, name)).Distinct(StringComparer.OrdinalIgnoreCase)];
            if (matches.Count == 1)
            {
                return matches[0];
            }

            if (matches.Count > 1)
            {
                List<string> exact = [.. matches.Where(p => PathEndsWith(p, name))];
                if (exact.Count == 1)
                {
                    return exact[0];
                }

                candidates = matches;
                return null;
            }

            if (ReferenceEquals(source, referenced) && ResolveProjectFile(baseDirectory, name) is { } path)
            {
                // Not a name Stryker would match, but a path from the base path: take it as meant.
                return path;
            }
        }

        return null;
    }

    private static IEnumerable<IEnumerable<string>> ProjectSources(IReadOnlyCollection<string> referenced, string? solution, string baseDirectory)
    {
        yield return referenced;
        if (solution is not null)
        {
            yield return SolutionProjects(solution);
        }

        yield return ProjectsUnder(baseDirectory, depth: 5);
    }

    private static bool ContainsName(string path, string name) =>
        path.Replace('\\', '/').Contains(name.Replace('\\', '/'), StringComparison.OrdinalIgnoreCase);

    private static IEnumerable<string> ProjectsUnder(string directory, int depth)
    {
        foreach (string project in ProjectFiles(directory))
        {
            yield return project;
        }

        if (depth == 0)
        {
            yield break;
        }

        string[] children;
        try
        {
            children = Directory.GetDirectories(directory);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            yield break;
        }

        foreach (string child in children.Where(c => !s_skippedDirectories.Contains(Path.GetFileName(c), StringComparer.OrdinalIgnoreCase)))
        {
            foreach (string project in ProjectsUnder(child, depth - 1))
            {
                yield return project;
            }
        }
    }

    /// <summary>The project files a .sln or .slnx lists, as full paths.</summary>
    internal static IReadOnlyList<string> SolutionProjects(string solution)
    {
        string directory = Path.GetDirectoryName(solution)!;
        IEnumerable<string> paths;
        if (solution.EndsWith(".slnx", StringComparison.OrdinalIgnoreCase))
        {
            paths = XDocument.Load(solution).Descendants()
                .Where(e => e.Name.LocalName == "Project")
                .Select(e => (string?)e.Attribute("Path"))
                .OfType<string>();
        }
        else
        {
            paths = File.ReadLines(solution)
                .Select(line => s_slnProject.Match(line))
                .Where(m => m.Success)
                .Select(m => m.Groups[1].Value);
        }

        return [.. paths
            .Where(p => p.EndsWith("proj", StringComparison.OrdinalIgnoreCase))
            .Select(p => FullPath(directory, p))
            .Where(File.Exists)];
    }

    private static readonly Regex s_slnProject = new("""^Project\("[^"]*"\)\s*=\s*"[^"]*"\s*,\s*"([^"]+)"\s*,""", RegexOptions.CultureInvariant);

    // Stryker matches a mutate glob against the file's path relative to the project, or its full path. A rooted glob
    // (only the full path can match it) becomes relative to the project, which is how mutate.net matches.
    private static string ProjectRelativeGlob(string glob, string? project)
    {
        bool exclude = glob.StartsWith('!');
        string pattern = exclude ? glob[1..] : glob;
        if (project is null || !Path.IsPathRooted(pattern))
        {
            return glob;
        }

        string relative = Path.GetRelativePath(Path.GetDirectoryName(project)!, pattern).Replace('\\', '/');
        return relative.StartsWith("../", StringComparison.Ordinal) ? glob : (exclude ? "!" : "") + relative;
    }

    private static bool PathEndsWith(string path, string name)
    {
        string normalized = name.Replace('\\', '/');
        string candidate = path.Replace('\\', '/');
        return candidate.EndsWith("/" + normalized, StringComparison.OrdinalIgnoreCase)
            || string.Equals(Path.GetFileName(candidate), normalized, StringComparison.OrdinalIgnoreCase)
            || string.Equals(Path.GetFileNameWithoutExtension(candidate), normalized, StringComparison.OrdinalIgnoreCase);
    }

    private static string Relative(string baseDirectory, string path) =>
        Path.GetRelativePath(baseDirectory, path).Replace('\\', '/');
}
