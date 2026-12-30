using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;
using MutateNet.Core;
using MutateNet.CSharp;
using MutateNet.Mtp;

namespace MutateNet.Cli;

/// <summary>
/// The settings files of a run. <c>mutate.json</c> holds the settings of every language at its top level, and those of
/// one language under <c>"languages"</c>; <c>mutate.&lt;language&gt;.json</c> beside it holds the same settings as such a
/// section. A language's file wins over its section, and that over the top level. Every file may be TOON
/// (<c>mutate.toon</c>) instead of JSON.
/// </summary>
internal sealed class ConfigFiles
{
    /// <summary>The name of the section with a part for each language.</summary>
    public const string LanguagesKey = "languages";

    private static readonly string[] s_extensions = [".json", ".toon"];

    /// <summary>The languages that settings can be for: their names in the files, and the components that mutate them.</summary>
    public static IReadOnlyList<(string Name, string Component)> Languages { get; } =
    [
        ("csharp", "csharp"), ("fsharp", "fsharp"), ("javascript", "js"), ("python", "python"), ("go", "go"),
        ("rust", "rust"), ("java", "java"), ("cpp", "cpp"), ("php", "php"),
    ];

    private static readonly Dictionary<string, string> s_components = Languages.ToDictionary(l => l.Name, l => l.Component, StringComparer.Ordinal);
    private static readonly Dictionary<string, string> s_names = Languages.ToDictionary(l => l.Component, l => l.Name, StringComparer.Ordinal);

    // Other names people may give a language's file or section.
    private static readonly string[] s_otherNames = ["cs", "fs", "js", "typescript", "ts", "py", "golang", "rs", "c", "c++", "cxx", "assembly", "asm"];

    private static readonly string[] s_dotnet = ["csharp", "fsharp"];
    private static readonly string[] s_compiled = ["rust", "cpp", "go"];

    /// <summary>The settings that are for some languages only; every other one is for all of them.</summary>
    internal static IReadOnlyDictionary<string, string[]> LanguageSettings { get; } = new Dictionary<string, string[]>(StringComparer.Ordinal)
    {
        ["solution"] = ["csharp"],
        ["projectFilter"] = ["csharp"],
        ["wasm"] = s_compiled,
        ["native"] = s_compiled,
        ["llvm"] = ["rust", "cpp"],
        ["llvmProgram"] = ["rust", "cpp"],
        ["testProjects"] = s_dotnet,
        ["targetFrameworks"] = s_dotnet,
        ["mutatorProfile"] = s_dotnet,
        ["mutationLevel"] = s_dotnet,
        ["propertySeed"] = s_dotnet,
        ["playwrightTimeoutMs"] = s_dotnet,
        ["guards"] = s_dotnet,
        ["precompile"] = s_dotnet,
        ["runSettings"] = s_dotnet,
        ["msBuildProperties"] = [.. s_dotnet, "cpp"],
        ["testFilter"] = [.. s_dotnet, "java", "cpp", "php"],
        ["ignoreMethods"] = s_dotnet,
        ["keepEquivalent"] = ["csharp"],
        ["disableEquivalentFilters"] = ["csharp"],
        ["ilMutation"] = ["csharp"],
        ["architectureTests"] = ["csharp"],
        ["testRunner"] = ["js"],
        ["testRunnerConfig"] = ["js"],
        ["testCommand"] = ["js"],
        ["testFiles"] = ["js"],
        ["testNodeArgs"] = ["js"],
        ["jsEngine"] = ["js"],
        ["checker"] = ["js"],
        ["pythonCoverage"] = ["python"],
        ["bytecodeMutation"] = ["java"],
    };

    // Settings of which one replaces the others: a more specific place that sets one of them unsets the rest.
    private static readonly string[] s_projects = ["project", "projects", "solution"];
    private static readonly string[] s_compiledFiles = ["wasm", "native", "llvm"];
    private static readonly string[][] s_alternatives = [s_projects, s_compiledFiles, ["mutatorProfile", "mutationLevel"]];

    private readonly Dictionary<string, JsonObject> _own = new(StringComparer.Ordinal);
    private readonly List<string> _files = [];
    private readonly List<string> _notes = [];
    private JsonObject _shared = [];

    private ConfigFiles(string baseDirectory) => BaseDirectory = baseDirectory;

    /// <summary>The folder that the relative paths in the files start from.</summary>
    public string BaseDirectory { get; }

    /// <summary>The files read, for messages; empty when there are none.</summary>
    public string Names => string.Join(", ", _files.Select(Path.GetFileName));

    /// <summary>The full paths of the files read.</summary>
    public IReadOnlyList<string> Paths => _files;

    /// <summary>What the user should know about the files: settings that have no effect, files that are not read.</summary>
    public IReadOnlyList<string> Notes => _notes;

    /// <summary>The one language the settings are for, when the file the user named is a language's file.</summary>
    public string? OnlyLanguage { get; private set; }

    /// <summary>The components of the languages whose own section or file says what to mutate.</summary>
    public IEnumerable<string> LanguagesWithTargets => Languages.Select(l => l.Component).Where(HasOwnTarget);

    /// <summary>The components of all languages that the settings name projects or compiled files for.</summary>
    public IReadOnlyList<string> TargetLanguages => [.. ((string?[])[.. LanguagesWithTargets, SharedTargetLanguage()]).OfType<string>().Distinct()];

    /// <summary>Whether the settings name a list of projects, or projects in more than one language.</summary>
    public bool NamesSeveralProjects => IsSet(_shared, "projects") || TargetLanguages.Count > 1;

    /// <summary>Whether the settings name compiled files, for any language.</summary>
    public bool NamesCompiledFiles => ((JsonObject[])[.. _own.Values, _shared]).Any(s => s_compiledFiles.Any(key => IsSet(s, key)));

    /// <summary>The name of a component's language in the settings files.</summary>
    public static string NameOf(string component) => s_names[component];

    /// <summary>The names of the languages, for messages.</summary>
    public static string LanguageNames => string.Join(", ", Languages.Select(l => l.Name));

    /// <summary>Whether a folder has a settings file of its own, for any language.</summary>
    public static bool AnyIn(string directory) =>
        s_extensions.Any(e => File.Exists(Path.Combine(directory, "mutate" + e)) || Languages.Any(l => File.Exists(Path.Combine(directory, $"mutate.{l.Name}{e}"))));

    /// <summary>
    /// Reads the settings files of a folder; or, given a file, that one alone (and the files of the languages beside it
    /// when it is a mutate.json or mutate.toon). Throws <see cref="InvalidDataException"/>, with the file, when one is not valid.
    /// </summary>
    public static async Task<ConfigFiles> ReadAsync(string directory, string? file, CancellationToken cancellationToken)
    {
        var files = new ConfigFiles(file is null ? directory : Path.GetDirectoryName(file)!);
        string? main = file ?? files.Find("mutate");
        if (file is not null && LanguageOfFile(file) is { } only)
        {
            files.OnlyLanguage = only;
            files._own[only] = await files.ReadFileAsync(file, only, cancellationToken);
            return files;
        }

        if (main is not null)
        {
            JsonObject content = await files.ReadFileAsync(main, null, cancellationToken);
            if (content.Remove(LanguagesKey, out JsonNode? sections) && sections is not null)
            {
                files.AddSections(Path.GetFileName(main), sections);
            }

            files._shared = content;
        }

        if (file is not null && !s_extensions.Any(e => string.Equals(Path.GetFileName(file), "mutate" + e, StringComparison.OrdinalIgnoreCase)))
        {
            return files; // a focused config stands alone
        }

        foreach ((string name, string component) in Languages)
        {
            if (files.Find($"mutate.{name}") is { } own)
            {
                JsonObject content = await files.ReadFileAsync(own, component, cancellationToken);
                files._own[component] = files._own.TryGetValue(component, out JsonObject? section) ? Merge(section, content) : content;
            }
        }

        foreach (string other in s_otherNames)
        {
            foreach (string path in s_extensions.Select(e => Path.Combine(files.BaseDirectory, $"mutate.{other}{e}")).Where(File.Exists))
            {
                files._notes.Add($"{Path.GetFileName(path)} is not read; the file for that language is mutate.{NameOf(InstalledComponents.ForLanguage(other)!)}{Path.GetExtension(path)}.");
            }
        }

        return files;
    }

    /// <summary>Settings that come from elsewhere (a Stryker.NET config, or none at all), for every language.</summary>
    public static ConfigFiles Of(MutateConfig config, string baseDirectory, string? file = null)
    {
        var files = new ConfigFiles(baseDirectory) { _shared = JsonSerializer.SerializeToNode(config, CliJsonContext.Default.MutateConfig)!.AsObject() };
        if (file is not null)
        {
            files._files.Add(file);
        }

        return files;
    }

    /// <summary>
    /// The settings for a language: its file over its section over the top level. An object such as "thresholds" is
    /// merged; any other value, a list too, replaces the one below it, and null brings the default back. A top-level
    /// project of another language is left out. Null: the top level alone.
    /// </summary>
    public MutateConfig ConfigFor(string? component)
    {
        var merged = (JsonObject)_shared.DeepClone();
        if (component is not null)
        {
            if (SharedTargetLanguage(component) is { } language && language != component)
            {
                merged.Remove("project");
                merged.Remove("solution");
            }

            if (HasOwnTarget(component) && !s_compiled.Contains(component))
            {
                Remove(merged, s_compiledFiles);
            }

            if (_own.TryGetValue(component, out JsonObject? own))
            {
                merged = Merge(merged, own);
            }
        }

        Remove(merged, [.. merged.Where(p => p.Value is null).Select(p => p.Key)]);
        return merged.Deserialize(CliJsonContext.Default.MutateConfig)!;
    }

    /// <summary>
    /// The language of the top level's "project" or "solution"; null when there is none, or its language cannot be told.
    /// <paramref name="preferred"/> is the language to look for in a folder that has projects in several.
    /// </summary>
    public string? SharedTargetLanguage(string? preferred = null) =>
        Text("project") is { } project ? LanguageOf(Path.GetFullPath(Path.Combine(BaseDirectory, project)), preferred)
        : Text("solution") is not null ? "csharp"
        : null;

    /// <summary>
    /// The component that mutates a project file, a folder with one, or a solution; null when it cannot be told. A .NET
    /// test project that references one project stands for that project.
    /// </summary>
    public static string? LanguageOf(string path, string? preferred = null)
    {
        if (Directory.Exists(path))
        {
            return (CliApp.FindProject(path, preferred) ?? CliApp.FindProject(path)) is { } found ? LanguageOf(found) : null;
        }

        if (SolutionFile.IsSolution(path))
        {
            return "csharp";
        }

        if (CliApp.IsDotnet(path) && TestProjects.IsTestProject(path) && TestProjects.References(path) is [{ } referenced])
        {
            path = referenced;
        }

        string component = InstalledComponents.ForProject(path);
        return component != "csharp" || path.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase) ? component : null;
    }

    private bool HasOwnTarget(string component) =>
        _own.TryGetValue(component, out JsonObject? own) && s_projects.Concat(s_compiledFiles).Any(key => IsSet(own, key));

    private string? Text(string key) => _shared[key] is JsonValue value ? value.GetValue<string>() : null;

    private static bool IsSet(JsonObject settings, string key) => settings[key] is not (null or JsonArray { Count: 0 });

    private static void Remove(JsonObject settings, IEnumerable<string> keys)
    {
        foreach (string key in keys)
        {
            settings.Remove(key);
        }
    }

    /// <summary>The settings of a more specific place over those of a more general one.</summary>
    private static JsonObject Merge(JsonObject general, JsonObject specific)
    {
        var merged = (JsonObject)general.DeepClone();
        foreach (string[] alternatives in s_alternatives.Where(a => a.Any(key => IsSet(specific, key))))
        {
            Remove(merged, alternatives);
        }

        foreach ((string key, JsonNode? value) in specific)
        {
            merged[key] = merged[key] is JsonObject below && value is JsonObject above ? Merge(below, above) : value?.DeepClone();
        }

        return merged;
    }

    /// <summary>The path of a settings file without its extension: the one in JSON or the one in TOON. Null: neither.</summary>
    private string? Find(string name)
    {
        string[] found = [.. s_extensions.Select(e => Path.Combine(BaseDirectory, name + e)).Where(File.Exists)];
        return found switch
        {
            [] => null,
            [string one] => one,
            _ => throw new InvalidDataException($"{BaseDirectory} has both {name}.json and {name}.toon. Keep one of them, or pick one with --config."),
        };
    }

    /// <summary>The component of a file named mutate.&lt;language&gt;.json or .toon.</summary>
    private static string? LanguageOfFile(string path) =>
        Path.GetFileName(path).ToLowerInvariant().Split('.') is ["mutate", string name, "json" or "toon"] ? s_components.GetValueOrDefault(name) : null;

    private void AddSections(string file, JsonNode sections)
    {
        if (sections is not JsonObject map)
        {
            throw new InvalidDataException($"{file}: \"{LanguagesKey}\" must be an object with a part for each language, such as \"csharp\": {{ ... }}.");
        }

        foreach ((string name, JsonNode? section) in map)
        {
            string where = $"{file}, {LanguagesKey}.{name}";
            if (!s_components.TryGetValue(name, out string? component))
            {
                string hint = InstalledComponents.ForLanguage(name) is { } other && s_names.ContainsKey(other) ? $"Use \"{NameOf(other)}\"" : $"Use {LanguageNames}";
                throw new InvalidDataException($"{file}: \"{LanguagesKey}\" has no language \"{name}\". {hint}.");
            }

            if (section is null)
            {
                continue;
            }

            _own[component] = section is JsonObject settings
                ? (JsonObject)settings.DeepClone()
                : throw new InvalidDataException($"{where}: expected an object with settings.");
            Check(_own[component], component, where);
        }
    }

    private async Task<JsonObject> ReadFileAsync(string path, string? component, CancellationToken cancellationToken)
    {
        string name = Path.GetFileName(path);
        JsonObject content = await ReadObjectAsync(path, cancellationToken);
        _files.Add(path);
        Check(content, component, name);
        return content;
    }

    /// <summary>Reads a JSON or TOON file with settings; an empty object for a file that holds null.</summary>
    internal static async Task<JsonObject> ReadObjectAsync(string path, CancellationToken cancellationToken)
    {
        string name = Path.GetFileName(path);
        try
        {
            string text = await File.ReadAllTextAsync(path, s_utf8, cancellationToken);
            JsonNode? node;
            if (IsToon(path))
            {
                node = Toon.Decode(text);
            }
            else
            {
                using JsonDocument document = JsonDocument.Parse(text, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
                node = Copy(document.RootElement);
            }

            return node is null ? [] : node as JsonObject ?? throw new InvalidDataException($"{name}: expected an object with settings.");
        }
        catch (Exception ex) when (ex is JsonException or FormatException or DecoderFallbackException)
        {
            throw new InvalidDataException($"{name}: {ex.Message}", ex);
        }
    }

    /// <summary>Whether a settings file is TOON, by its name.</summary>
    internal static bool IsToon(string path) => path.EndsWith(".toon", StringComparison.OrdinalIgnoreCase);

    private static readonly UTF8Encoding s_utf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    // JsonNode.Parse makes objects that throw when a name is there twice; here the last one wins, as in a JsonSerializer.
    private static JsonNode? Copy(JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Null:
                return null;
            case JsonValueKind.Object:
                var map = new JsonObject();
                foreach (JsonProperty property in element.EnumerateObject())
                {
                    map[property.Name] = Copy(property.Value);
                }

                return map;
            case JsonValueKind.Array:
                return new JsonArray([.. element.EnumerateArray().Select(Copy)]);
            default:
                return JsonValue.Create(element.Clone());
        }
    }

    /// <summary>Checks the types of the settings in one place, so an error can name it, and notes those without effect there.</summary>
    private void Check(JsonObject settings, string? component, string where)
    {
        try
        {
            settings.Deserialize(CliJsonContext.Default.MutateConfig);
        }
        catch (JsonException ex)
        {
            // The message ends with a place in the bytes of a copy of the settings, which says nothing about the file.
            throw new InvalidDataException($"{where}: {ex.Message.Split(" | LineNumber:")[0]}", ex);
        }

        foreach ((string key, JsonNode? _) in settings)
        {
            if (component is null && key == LanguagesKey)
            {
                continue;
            }

            if (!SettingNames.Contains(key))
            {
                _notes.Add($"{where}: there is no setting \"{key}\", so it has no effect.");
            }
            else if (component is not null && LanguageSettings.TryGetValue(key, out string[]? components) && !components.Contains(component))
            {
                _notes.Add($"{where}: \"{key}\" is not a setting for {NameOf(component)}, so it has no effect.");
            }
        }
    }

    /// <summary>The names of the settings.</summary>
    internal static IReadOnlySet<string> SettingNames { get; } =
        CliJsonContext.Default.MutateConfig.Properties.Select((JsonPropertyInfo p) => p.Name).ToHashSet(StringComparer.Ordinal);
}
