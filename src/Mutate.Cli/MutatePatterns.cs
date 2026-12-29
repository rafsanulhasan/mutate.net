using MutateNet.Core;

namespace MutateNet.Cli;

/// <summary>
/// Which of a run's <c>--mutate</c> patterns match a file. A run whose patterns match nothing has no mutants, and would
/// pass every threshold: a typo must stop it instead.
/// </summary>
internal sealed class MutatePatterns
{
    private static readonly HashSet<string> s_skippedFolders = new(StringComparer.OrdinalIgnoreCase) { "bin", "obj", "node_modules", "target", "vendor", "venv", "__pycache__" };

    private readonly List<string> _asked = [];
    private readonly HashSet<string> _matched = new(StringComparer.Ordinal);

    /// <summary>The patterns that match no file of any project looked at, in the order given.</summary>
    public IReadOnlyList<string> Unmatched => [.. _asked.Where(p => !_matched.Contains(p))];

    /// <summary>True when there are patterns, and none matches a file.</summary>
    public bool MatchNothing => _asked.Count > 0 && _matched.Count == 0;

    /// <summary>Compares the patterns with the files of one project.</summary>
    /// <param name="patterns">The patterns, without the ones that leave files out.</param>
    /// <param name="directory">The project's folder, where the patterns start.</param>
    /// <param name="component">The project's language, as <see cref="InstalledComponents.ForProject"/> gives it.</param>
    /// <param name="mutated">The files that have mutants: they can be outside the folder, or generated and not on disk.</param>
    public void Look(IReadOnlyList<string> patterns, string directory, string component, IEnumerable<string> mutated)
    {
        _asked.AddRange(patterns.Except(_asked, StringComparer.Ordinal));
        List<Glob> open = [.. patterns.Where(p => !_matched.Contains(p)).Select(p => new Glob(p))];
        if (open.Count == 0)
        {
            return;
        }

        Match(open, mutated.Distinct(StringComparer.Ordinal));
        if (open.Count > 0)
        {
            // A file without mutants, such as one that holds an interface, is no typo.
            Match(open, Files(directory, component));
        }
    }

    /// <summary>Takes over what another run over some of the projects found.</summary>
    public void Add(MutatePatterns part)
    {
        _asked.AddRange(part._asked.Except(_asked, StringComparer.Ordinal));
        _matched.UnionWith(part._matched);
    }

    /// <summary>What to tell when <see cref="MatchNothing"/>.</summary>
    public string Error() =>
        $"No file matches --mutate {string.Join(", ", _asked)}. The patterns start from the project's folder; **/ in front of a name finds it in any folder below.";

    /// <summary>What to tell about patterns that match nothing while others do; null when there is nothing to tell.</summary>
    public string? Warning()
    {
        // **/*.razor in a config is about what may come one day.
        string[] names = [.. Unmatched.Where(p => !(p.StartsWith("**/*.", StringComparison.Ordinal) && LanguageGlobs.ComponentOf(p) is not null))];
        return names.Length == 0 || MatchNothing ? null : $"warning: no file matches --mutate {string.Join(", ", names)}.";
    }

    private void Match(List<Glob> open, IEnumerable<string> files)
    {
        foreach (string file in files)
        {
            foreach (Glob glob in open.Where(g => g.IsMatch(file)).ToArray())
            {
                _matched.Add(glob.Pattern);
                open.Remove(glob);
            }

            if (open.Count == 0)
            {
                return;
            }
        }
    }

    private static IEnumerable<string> Files(string directory, string component)
    {
        var folders = new Stack<string>([directory]);
        var options = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        while (folders.TryPop(out string? folder))
        {
            if (!Directory.Exists(folder))
            {
                continue;
            }

            foreach (string file in Directory.EnumerateFiles(folder, "*", options).Where(f => LanguageGlobs.ComponentOf(f) == component))
            {
                yield return Path.GetRelativePath(directory, file);
            }

            foreach (string child in Directory.EnumerateDirectories(folder, "*", options))
            {
                string name = Path.GetFileName(child);
                if (!name.StartsWith('.') && !s_skippedFolders.Contains(name))
                {
                    folders.Push(child);
                }
            }
        }
    }
}
