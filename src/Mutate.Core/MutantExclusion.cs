namespace MutateNet.Core;

/// <summary>
/// A place in the code whose mutants are left out, or tested in spite of something wider that leaves them out: a comment, a block or
/// an attribute. It holds a mutant that starts in it. Lines and columns are 1-based; the end is not part of it.
/// </summary>
/// <param name="File">The file, as <see cref="Mutant.FilePath"/> names it; null for every file.</param>
/// <param name="StartLine">The line it starts on.</param>
/// <param name="StartColumn">The column it starts in.</param>
/// <param name="EndLine">The line of its end.</param>
/// <param name="EndColumn">The column of its end.</param>
/// <param name="Mutators">Mutator ids and groups (<c>arith.*</c>); empty for every mutator.</param>
/// <param name="Form">What it is, as messages name it: <c>mutate-disable-line</c>.</param>
/// <param name="DeclaredFile">The file it is written in.</param>
/// <param name="DeclaredLine">The line it is written on.</param>
public sealed record MutantExclusion(
    string? File,
    int StartLine,
    int StartColumn,
    int EndLine,
    int EndColumn,
    IReadOnlyList<string> Mutators,
    string Form,
    string DeclaredFile,
    int DeclaredLine)
{
    /// <summary>True for one that switches its mutants on again.</summary>
    public bool Enables { get; init; }

    /// <summary>True for a comment about one line, which is closer to a mutant than anything else.</summary>
    public bool IsLine { get; init; }

    /// <summary>Why, in the words of who wrote it.</summary>
    public string? Reason { get; init; }

    /// <summary>
    /// Where the declaration starts that it stands on, when it covers only a part of that: <c>Scope = "namespace"</c> covers the
    /// namespace's own types. It counts as if it started there.
    /// </summary>
    public (int Line, int Column)? StandsAt { get; init; }

    /// <summary>What the report says about a mutant that it leaves out.</summary>
    public string StatusReason => $"Left out by {Form} ({DeclaredFile}:{DeclaredLine}){(Reason is null ? "." : $": {Reason}")}";

    internal bool Holds(int line, int column) =>
        (line > StartLine || (line == StartLine && column >= StartColumn)) && (line < EndLine || (line == EndLine && column < EndColumn));

    internal bool Names(string mutatorId) => Mutators.Count == 0 || Mutators.Any(m => MutatorProfiles.Matches(m, mutatorId));
}

/// <summary>Something wrong with a comment, a block, an attribute or a setting that leaves mutants out.</summary>
/// <param name="File">The file, or the option.</param>
/// <param name="Line">The line, 1-based; 0 when it is about no line.</param>
/// <param name="Message">What is wrong.</param>
/// <param name="IsError">True when the run cannot start with it.</param>
public sealed record ExclusionProblem(string File, int Line, string Message, bool IsError = true)
{
    /// <inheritdoc />
    public override string ToString() => Line > 0 ? $"{File}:{Line}: {Message}" : $"{File}: {Message}";
}

/// <summary>The exclusions of a project, to ask which one decides about a mutant.</summary>
public sealed class MutantExclusions
{
    private readonly Dictionary<string, MutantExclusion[]> _byFile;
    private readonly MutantExclusion[] _everywhere;

    /// <summary>Takes the exclusions in any order.</summary>
    public MutantExclusions(IEnumerable<MutantExclusion> exclusions)
    {
        ILookup<string, MutantExclusion> byFile = exclusions.ToLookup(e => e.File ?? "", StringComparer.Ordinal);
        _everywhere = [.. byFile[""]];
        _byFile = byFile.Where(g => g.Key.Length > 0).ToDictionary(g => g.Key, g => Closest(g).ToArray(), StringComparer.Ordinal);
    }

    /// <summary>
    /// The closest exclusion that names the mutator: the line's own comment, then whatever starts last of all that hold the place, and
    /// what is about the whole project at the end. Null when none does.
    /// </summary>
    public MutantExclusion? Find(string file, int line, int column, string mutatorId)
    {
        column = Math.Max(1, column); // compiled code can know the line alone
        return _byFile.GetValueOrDefault(file, []).Concat(_everywhere).FirstOrDefault(e => (e.File is null || e.Holds(line, column)) && e.Names(mutatorId));
    }

    private static IEnumerable<MutantExclusion> Closest(IEnumerable<MutantExclusion> exclusions) => exclusions
        .OrderByDescending(e => e.IsLine)
        .ThenByDescending(e => e.StandsAt ?? (e.StartLine, e.StartColumn))
        .ThenBy(e => (e.EndLine, e.EndColumn));
}
