using System.Globalization;
using System.Text.Json;
using MutateNet.Core;
using MutateNet.CSharp;
using MutateNet.Mtp;

namespace MutateNet.Cli;

/// <summary>
/// Reads a Stryker.NET <c>stryker-config.json</c> and turns it into a <see cref="MutateConfig"/>, so a project that
/// already runs Stryker.NET can switch without rewriting its settings. Paths come out relative to the Stryker file's
/// folder, so a mutate.json written beside it works from the same place <c>dotnet stryker</c> ran.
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
    /// Reads and converts a stryker-config.json. Paths in the result are relative to <paramref name="targetDirectory"/>,
    /// the folder the mutate.json will be written to (default: the Stryker file's folder).
    /// </summary>
    public static async Task<ImportResult> ImportAsync(string path, CancellationToken cancellationToken, string? targetDirectory = null)
    {
        string fullPath = Path.GetFullPath(path);
        if (!fullPath.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"{Path.GetFileName(path)}: only the JSON form of the Stryker config can be read. Convert the YAML file to stryker-config.json first.");
        }

        await using FileStream stream = File.OpenRead(fullPath);
        using JsonDocument document = await JsonDocument.ParseAsync(stream, s_documentOptions, cancellationToken).ConfigureAwait(false);
        string baseDirectory = Path.GetDirectoryName(fullPath)!;
        return Import(document.RootElement, baseDirectory, targetDirectory is null ? baseDirectory : Path.GetFullPath(targetDirectory));
    }

    /// <summary>
    /// Converts a parsed stryker-config.json whose paths are relative to <paramref name="baseDirectory"/>; the
    /// result's paths are relative to <paramref name="targetDirectory"/> (default: the same folder).
    /// </summary>
    public static ImportResult Import(JsonElement root, string baseDirectory, string? targetDirectory = null)
    {
        string target = targetDirectory ?? baseDirectory;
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

        // Test projects: listed, or (Stryker's default) the one .csproj in the folder it runs from.
        List<string> testProjects = Strings(settings, "test-projects");
        if (testProjects.Count == 0 && TryGet(settings, "test-project", out JsonElement single) && single.ValueKind == JsonValueKind.String)
        {
            testProjects.Add(single.GetString()!);
        }

        List<string> testProjectPaths = [.. testProjects.Select(t => ResolveProjectFile(baseDirectory, t)).OfType<string>()];
        if (testProjects.Count > 0)
        {
            config.TestProjects = [.. testProjectPaths.Select(p => Relative(target, p))];
            foreach (string missing in testProjects.Where(t => ResolveProjectFile(baseDirectory, t) is null))
            {
                notes.Add($"test-projects: {missing} was not found; check the path in mutate.json.");
            }
        }
        else if (Directory.GetFiles(baseDirectory, "*.csproj") is [string here])
        {
            // Stryker's convention. Beside the Stryker file mutate.net finds it the same way; elsewhere, write it down.
            testProjectPaths.Add(here);
            if (!string.Equals(Path.GetFullPath(target), Path.GetFullPath(baseDirectory), StringComparison.OrdinalIgnoreCase))
            {
                config.TestProjects = [Relative(target, here)];
            }
        }

        // Project under test: Stryker gives a file name to look for among the test projects' references.
        HashSet<string> referenced = new(testProjectPaths.SelectMany(TestProjects.References), StringComparer.OrdinalIgnoreCase);
        string? projectName = String(settings, "project") ?? String(settings, "project-file");
        if (projectName is not null)
        {
            string? match = referenced.FirstOrDefault(r => PathEndsWith(r, projectName))
                ?? ResolveProjectFile(baseDirectory, projectName);
            if (match is null)
            {
                config.Project = projectName;
                notes.Add($"project: {projectName} is not referenced by the test projects; check the path in mutate.json.");
            }
            else
            {
                config.Project = Relative(target, match);
            }
        }
        else if (referenced.Count == 1)
        {
            config.Project = Relative(target, referenced.First());
        }
        else if (referenced.Count > 1)
        {
            notes.Add($"project: the test projects reference {referenced.Count} projects; set \"project\" in mutate.json to the one to mutate.");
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
                config.Mutate.Add(glob);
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
        ("solution", "not needed; mutate.net loads the one project and its test projects. Dropped."),
        ("coverage-analysis", "mutate.net always records per-test coverage. Dropped."),
        ("mutation-level", "mutate.net has no levels and runs every mutator not excluded. Dropped."),
        ("ignore-methods", "not supported yet; use exclude-mutators or // mutate-disable-next-line comments. Dropped."),
        ("test-case-filter", "not supported. Dropped."),
        ("disable-bail", "mutate.net stops at the first failing test. Dropped."),
        ("disable-mix-mutants", "mutate.net always tests one mutant per run. Dropped."),
        ("dashboard-url", "the Stryker dashboard is not supported. Dropped."),
        ("project-info", "the Stryker dashboard is not supported. Dropped."),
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

    private static string? ResolveProjectFile(string baseDirectory, string path)
    {
        string full = Path.GetFullPath(Path.Combine(baseDirectory, path.Replace('\\', Path.DirectorySeparatorChar)));
        if (File.Exists(full))
        {
            return full;
        }

        return Directory.Exists(full) && Directory.GetFiles(full, "*.csproj") is [string only] ? only : null;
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
