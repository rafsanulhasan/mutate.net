using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace MutateNet.Core;

/// <summary>What <c>.editorconfig</c> says about the mutants of a file.</summary>
public enum MutatorLevel
{
    /// <summary>The mutant is not tested.</summary>
    None,

    /// <summary>See <see cref="SurvivorSeverity.Silent"/>.</summary>
    Silent,

    /// <summary>See <see cref="SurvivorSeverity.Suggestion"/>.</summary>
    Suggestion,

    /// <summary>See <see cref="SurvivorSeverity.Warning"/>.</summary>
    Warning,

    /// <summary>See <see cref="SurvivorSeverity.Error"/>.</summary>
    Error,
}

/// <summary>
/// Reads <c>mutate_mutator.&lt;id, group or default&gt;.severity</c> from the <c>.editorconfig</c> files that apply to a file: those of its
/// folder and the folders above it, up to one with <c>root = true</c>. A closer file wins, and in a file the later line.
/// </summary>
public sealed partial class EditorConfigLevels
{
    private const string FileName = ".editorconfig";
    private const string Prefix = "mutate_mutator";

    private readonly Func<string, string?> _read;
    private readonly ConcurrentDictionary<string, Config?> _files = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, Dictionary<string, Setting>> _settings = new(StringComparer.Ordinal);

    /// <summary>Reads the files from disk, or with <paramref name="read"/>, which gives null for one that is not there.</summary>
    public EditorConfigLevels(Func<string, string?>? read = null) =>
        _read = read ?? (path => File.Exists(path) ? File.ReadAllText(path) : null);

    /// <summary>A level and where it is set.</summary>
    /// <param name="Level">The level.</param>
    /// <param name="Name">The mutator, group or <c>default</c> it is set for.</param>
    /// <param name="File">The .editorconfig.</param>
    /// <param name="Line">Its line.</param>
    public sealed record Setting(MutatorLevel Level, string Name, string File, int Line);

    private sealed record Entry(Glob Files, string Key, Setting? Setting);

    private sealed record Glob(Regex? Pattern, IReadOnlyList<(int First, int Last)> Numbers)
    {
        public bool IsMatch(string path)
        {
            Match match = Pattern!.Match(path);
            return match.Success && Numbers.Select((range, i) => (range, Text: match.Groups[$"n{i}"].Value))
                .All(n => int.TryParse(n.Text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int number) && number >= n.range.First && number <= n.range.Last);
        }
    }

    private sealed record Config(bool IsRoot, IReadOnlyList<Entry> Entries, IReadOnlyList<ExclusionProblem> Problems, IReadOnlyList<Setting> Names);

    /// <summary>The names set in the files read so far, to check that they exist.</summary>
    public IReadOnlyList<Setting> Names => [.. _files.Values.OfType<Config>().SelectMany(c => c.Names).OrderBy(n => n.File, StringComparer.Ordinal).ThenBy(n => n.Line)];

    /// <summary>What is wrong with the files read so far.</summary>
    public IReadOnlyList<ExclusionProblem> Problems => [.. _files.Values.OfType<Config>().SelectMany(c => c.Problems).OrderBy(p => p.File, StringComparer.Ordinal).ThenBy(p => p.Line)];

    /// <summary>
    /// The level of a mutator in a file, by its full path: that of the mutator itself, else of its closest group, else the default. Null when
    /// nothing is set.
    /// </summary>
    public Setting? Find(string path, string mutatorId)
    {
        ArgumentNullException.ThrowIfNull(mutatorId);
        Dictionary<string, Setting> settings = _settings.GetOrAdd(Path.GetFullPath(path), Read);
        if (settings.Count == 0)
        {
            return null;
        }

        for (string name = mutatorId.ToLowerInvariant(); ; name = name[..name.LastIndexOf('.')])
        {
            if (settings.TryGetValue(name, out Setting? setting))
            {
                return setting;
            }

            if (!name.Contains('.', StringComparison.Ordinal))
            {
                return settings.GetValueOrDefault("default");
            }
        }
    }

    private Dictionary<string, Setting> Read(string path)
    {
        var configs = new List<(string Folder, Config Config)>();
        for (string? folder = Path.GetDirectoryName(path); folder is not null; folder = Path.GetDirectoryName(folder))
        {
            string file = Path.Combine(folder, FileName);
            if (_files.GetOrAdd(file, f => _read(f) is { } text ? Parse(f, text) : null) is { } config)
            {
                configs.Add((folder, config));
                if (config.IsRoot)
                {
                    break;
                }
            }
        }

        var settings = new Dictionary<string, Setting>(StringComparer.Ordinal);
        foreach ((string folder, Config config) in Enumerable.Reverse(configs))
        {
            string relative = "/" + Path.GetRelativePath(folder, path).Replace('\\', '/');
            foreach (Entry entry in config.Entries.Where(e => e.Files.IsMatch(relative)))
            {
                if (entry.Setting is null)
                {
                    settings.Remove(entry.Key);
                }
                else
                {
                    settings[entry.Key] = entry.Setting;
                }
            }
        }

        return settings;
    }

    private static Config Parse(string file, string text)
    {
        bool isRoot = false;
        Glob? section = null;
        var entries = new List<Entry>();
        var problems = new List<ExclusionProblem>();
        var names = new List<Setting>();
        string[] lines = text.Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i].Trim();
            if (line.Length == 0 || line[0] is '#' or ';')
            {
                continue;
            }

            if (line[0] == '[' && line.LastIndexOf(']') is var close and > 0)
            {
                section = Compile(line[1..close]);
                continue;
            }

            int equals = line.IndexOf('=', StringComparison.Ordinal);
            if (equals < 0)
            {
                continue;
            }

            string key = line[..equals].TrimEnd().ToLowerInvariant();
            string value = Comment().Replace(line[(equals + 1)..], "").Trim().ToLowerInvariant();
            if (section is null)
            {
                isRoot |= key == "root" && value == "true";
            }

            if (!key.StartsWith(Prefix, StringComparison.Ordinal))
            {
                continue;
            }

            Match match = Key().Match(key);
            if (!match.Success)
            {
                string hint = key.Contains('*', StringComparison.Ordinal) ? " A group is written without .*, because .NET skips a line with a * in its key." : "";
                problems.Add(new(file, i + 1, $"'{key}' is no setting. Write mutate_mutator.<mutator, group or default>.severity.{hint}"));
            }
            else if (section is null)
            {
                problems.Add(new(file, i + 1, $"'{key}' stands in front of the first section, so it applies to no file. Put it under one such as [*.cs]."));
            }
            else if (value == "unset")
            {
                entries.Add(new(section, match.Groups["name"].Value, null));
            }
            else if (!Enum.TryParse(value, ignoreCase: true, out MutatorLevel level) || !char.IsAsciiLetter(value[0]))
            {
                problems.Add(new(file, i + 1, $"'{value}' is no level of {key}. There are error, warning, suggestion, silent and none."));
            }
            else
            {
                var setting = new Setting(level, match.Groups["name"].Value, file, i + 1);
                entries.Add(new(section, setting.Name, setting));
                names.Add(setting);
            }
        }

        return new(isRoot, entries, problems, names);
    }

    /// <summary>The pattern of a section, for a path that starts with a slash at the file's folder.</summary>
    private static Glob Compile(string glob)
    {
        // Without a slash it is about names in every folder; else it starts at the folder of the file.
        var pattern = new StringBuilder(glob.Contains('/', StringComparison.Ordinal) ? "^/" : "^/(?:.*/)?");
        var numbers = new List<(int, int)>();
        glob = glob.TrimStart('/');
        int braces = 0;
        bool balanced = glob.Count(c => c == '{') == glob.Count(c => c == '}');
        for (int i = 0; i < glob.Length; i++)
        {
            char c = glob[i];
            switch (c)
            {
                case '\\' when i + 1 < glob.Length:
                    pattern.Append(Regex.Escape(glob[++i].ToString()));
                    break;
                case '*' when i + 1 < glob.Length && glob[i + 1] == '*':
                    i++;
                    if (i + 1 < glob.Length && glob[i + 1] == '/' && (i < 2 || glob[i - 2] == '/'))
                    {
                        i++;
                        pattern.Append("(?:.*/)?"); // a/**/b is also a/b
                    }
                    else
                    {
                        pattern.Append(".*");
                    }

                    break;
                case '*':
                    pattern.Append("[^/]*");
                    break;
                case '?':
                    pattern.Append("[^/]");
                    break;
                case '[' when glob.IndexOf(']', i + 1) is var end and > 0 && !glob[i..end].Contains('/', StringComparison.Ordinal):
                    string set = glob[(i + 1)..end];
                    bool not = set.StartsWith('!');
                    pattern.Append(not ? "[^" : "[").Append(Regex.Replace(not ? set[1..] : set, @"[\\\[\]^]", @"\$0")).Append(']');
                    i = end;
                    break;
                case '{' when balanced && Numbers().Match(glob, i) is { Success: true } range:
                    int first = int.Parse(range.Groups[1].Value, CultureInfo.InvariantCulture);
                    int last = int.Parse(range.Groups[2].Value, CultureInfo.InvariantCulture);
                    pattern.Append(CultureInfo.InvariantCulture, $"(?<n{numbers.Count}>[+-]?\\d+)");
                    numbers.Add((Math.Min(first, last), Math.Max(first, last)));
                    i += range.Length - 1;
                    break;
                case '{' when balanced && !glob[i..glob.IndexOf('}', i)].Contains(',', StringComparison.Ordinal):
                    int single = glob.IndexOf('}', i); // {one} is no choice: the braces are part of the name
                    pattern.Append(Regex.Escape(glob[i..(single + 1)]));
                    i = single;
                    break;
                case '{' when balanced:
                    braces++;
                    pattern.Append("(?:");
                    break;
                case '}' when braces > 0:
                    braces--;
                    pattern.Append(')');
                    break;
                case ',' when braces > 0:
                    pattern.Append('|');
                    break;
                default:
                    pattern.Append(Regex.Escape(c.ToString()));
                    break;
            }
        }

        try
        {
            return new(new Regex(pattern.Append('$').ToString(), RegexOptions.CultureInvariant), numbers);
        }
        catch (ArgumentException)
        {
            return new(new Regex("(?!)"), []); // a section that nothing can match, as other readers of the file see it
        }
    }

    [GeneratedRegex(@"\s[#;].*$")]
    private static partial Regex Comment();

    [GeneratedRegex(@"^mutate_mutator\.(?<name>[a-z0-9_-]+(?:\.[a-z0-9_-]+)*)\.severity$")]
    private static partial Regex Key();

    [GeneratedRegex(@"\G\{([+-]?\d+)\.\.([+-]?\d+)\}")]
    private static partial Regex Numbers();
}
