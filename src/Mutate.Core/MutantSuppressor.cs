namespace MutateNet.Core;

/// <summary>
/// Leaves mutants out before the tests: those outside the lines of <c>--mutate</c> are dropped, and those that a comment, a block, an
/// attribute or <c>.editorconfig</c> names are ignored. It works on the finished mutants, by their file, line and mutator, so every
/// language has the same rules, compiled code included.
/// </summary>
public sealed class MutantSuppressor
{
    private readonly EditorConfigLevels _levels;
    private readonly Func<string, string?> _unknown;

    /// <summary>What was wrong in the projects looked at, once each.</summary>
    private readonly List<ExclusionProblem> _problems = [];

    /// <summary>What was found for each lines pattern.</summary>
    private readonly Dictionary<FileLines, SeenLines> _lines = [];

    private sealed class SeenLines(FileLines asked)
    {
        public int Longest { get; set; }

        public bool HasMutants { get; set; }

        public IEnumerable<ExclusionProblem> Problems()
        {
            string lines = asked.First == asked.Last ? $"{asked.First}" : $"{asked.First}-{asked.Last}";
            if (Longest > 0 && Longest < asked.First)
            {
                yield return new("--mutate", 0, $"{asked.Pattern}:{lines}: the file has only {Longest} lines.");
            }
            else if (Longest > 0 && !HasMutants)
            {
                yield return new("--mutate", 0, $"{asked.Pattern}:{lines}: no mutant starts in these lines.", IsError: false);
            }
        }
    }

    /// <param name="unknown">Null for the name of a mutator or a group, else what to say about it.</param>
    /// <param name="levels">The levels; null reads the files on disk.</param>
    public MutantSuppressor(Func<string, string?> unknown, EditorConfigLevels? levels = null) =>
        (_unknown, _levels) = (unknown, levels ?? new EditorConfigLevels());

    /// <summary>What was wrong in the projects looked at, errors and warnings, each once.</summary>
    public IReadOnlyList<ExclusionProblem> Problems => [.. _problems
        .Concat(_lines.Values.SelectMany(l => l.Problems()))
        .Concat(_levels.Problems)
        .Concat(_levels.Names
            .Where(n => n.Name != "default" && _unknown(n.Name) is not null && _unknown(n.Name + ".*") is not null)
            .Select(n => new ExclusionProblem(n.File, n.Line, _unknown(n.Name)!.Replace(".*'", "'", StringComparison.Ordinal))))
        .Distinct()];

    /// <summary>Looks at the mutants of one project and returns those of the lines that the run is about.</summary>
    /// <param name="result">The mutants, and what the language module found in the code.</param>
    /// <param name="filter">What the run was given.</param>
    /// <param name="read">The text of a file by its path in <see cref="Mutant.FilePath"/>; null when there is none.</param>
    public MutationBuildResult Apply(MutationBuildResult result, MutationFilter filter, Func<string, string?> read)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(filter);
        ArgumentNullException.ThrowIfNull(read);
        string directory = Path.GetDirectoryName(Path.GetFullPath(result.ProjectPath))!;
        var exclusions = new List<MutantExclusion>(result.Exclusions);
        _problems.AddRange(result.ExclusionProblems.Select(p => p with { File = Path.Combine(directory, p.File) }));
        foreach (string file in result.Mutants.Select(m => m.FilePath).Distinct(StringComparer.Ordinal))
        {
            if (read(file) is { } text)
            {
                (IReadOnlyList<MutantExclusion> found, IReadOnlyList<ExclusionProblem> problems) = SuppressionComments.Read(file, text);
                exclusions.AddRange(found);
                _problems.AddRange(problems.Select(p => p with { File = Path.Combine(directory, p.File) }));
                Look(filter.IncludeLines, file, text, result.Mutants);
            }
        }

        foreach (MutantExclusion exclusion in exclusions)
        {
            _problems.AddRange(exclusion.Mutators.Select(_unknown).OfType<string>()
                .Select(message => new ExclusionProblem(Path.Combine(directory, exclusion.DeclaredFile), exclusion.DeclaredLine, message)));
        }

        var index = new MutantExclusions(exclusions);
        var lines = new LineSelection(filter);
        Mutant[] kept = [.. result.Mutants.Where(m => lines.Includes(m.FilePath, m.Location.StartLine))];
        foreach (Mutant mutant in kept.Where(m => !m.Suppressed))
        {
            Judge(mutant, index, Path.Combine(directory, mutant.FilePath));
        }

        return kept.Length == result.Mutants.Count ? result : result with
        {
            Mutants = kept,
            LastMutantId = result.LastMutantId,
            EquivalentMutants = [.. result.EquivalentMutants.Where(e => lines.Includes(e.FilePath, e.Line))],
        };
    }

    private void Look(IReadOnlyList<FileLines> asked, string file, string text, IReadOnlyList<Mutant> mutants)
    {
        foreach (FileLines lines in asked.Where(l => new Glob(l.Pattern).IsMatch(file)))
        {
            if (!_lines.TryGetValue(lines, out SeenLines? seen))
            {
                _lines[lines] = seen = new SeenLines(lines);
            }

            seen.Longest = Math.Max(seen.Longest, text.AsSpan().TrimEnd('\n').Count('\n') + 1);
            seen.HasMutants |= mutants.Any(m => m.FilePath == file && lines.First <= m.Location.StartLine && m.Location.StartLine <= lines.Last);
        }
    }

    private void Judge(Mutant mutant, MutantExclusions exclusions, string path)
    {
        EditorConfigLevels.Setting? level = _levels.Find(path, mutant.MutatorId);
        if (level?.Level is { } set and not (MutatorLevel.None or MutatorLevel.Warning))
        {
            mutant.Severity = Enum.Parse<SurvivorSeverity>(set.ToString());
        }

        // A mutant that does not compile is left out too; one that the build itself leaves out has its own reason.
        if (mutant.Status is not (MutantStatus.Pending or MutantStatus.CompileError) && mutant.StatusReason?.StartsWith("Disabled by", StringComparison.Ordinal) != true)
        {
            return;
        }

        if (exclusions.Find(mutant.FilePath, mutant.Location.StartLine, mutant.Location.StartColumn, mutant.MutatorId) is { } closest)
        {
            if (!closest.Enables)
            {
                mutant.Suppress(closest.StatusReason);
            }
        }
        else if (level is { Level: MutatorLevel.None })
        {
            mutant.Suppress($"Left out by .editorconfig ({Path.GetRelativePath(Path.GetDirectoryName(path)!, level.File).Replace('\\', '/')}:{level.Line}).");
        }
    }
}

/// <summary>Which lines a run is about, from <see cref="MutationFilter.IncludeLines"/> and <see cref="MutationFilter.ExcludeLines"/>.</summary>
public sealed class LineSelection
{
    private readonly (Glob Files, FileLines Lines)[] _include;
    private readonly (Glob Files, FileLines Lines)[] _exclude;
    private readonly Glob[] _whole;

    /// <summary>Reads the filter.</summary>
    public LineSelection(MutationFilter filter)
    {
        ArgumentNullException.ThrowIfNull(filter);
        _include = [.. filter.IncludeLines.Select(l => (new Glob(l.Pattern), l))];
        _exclude = [.. filter.ExcludeLines.Select(l => (new Glob(l.Pattern), l))];
        HashSet<string> limited = [.. filter.IncludeLines.Select(l => l.Pattern)];
        _whole = _include.Length == 0 ? [] : [.. filter.IncludeFiles.Where(p => !limited.Contains(p)).Select(p => new Glob(p))];
    }

    /// <summary>True when the run is about this line of the file.</summary>
    public bool Includes(string file, int line)
    {
        bool Holds((Glob Files, FileLines Lines) part) => part.Lines.First <= line && line <= part.Lines.Last && part.Files.IsMatch(file);
        return (_include.Length == 0 || _include.Any(Holds) || _whole.Any(g => g.IsMatch(file))) && !_exclude.Any(Holds);
    }
}
