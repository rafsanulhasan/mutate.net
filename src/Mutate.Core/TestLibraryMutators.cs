using System.IO.Enumeration;
using System.Text.RegularExpressions;

namespace MutateNet.Core;

/// <summary>Mutators that a test project's use of a library turns on.</summary>
/// <param name="Library">The library found, such as <c>CsCheck</c>.</param>
/// <param name="Patterns">The mutator patterns to include, such as <c>property.parallel.*</c>.</param>
public sealed record TestLibraryMatch(string Library, IReadOnlyList<string> Patterns);

/// <summary>
/// Finds the FsCheck and CsCheck tests in test projects and the mutators written for the kinds of tests they hold
/// (model-based, parallel, equality, ...), by looking for the libraries' API names in the test sources. Text is
/// enough, so nothing has to be compiled first; names in strings and comments don't count.
/// </summary>
public static partial class TestLibraryMutators
{
    private static readonly string[] s_skippedDirectories = ["bin", "obj", "node_modules", ".git", ".vs", ".mutate"];

    // What turns each group on, besides the library itself. A null pattern: any test that uses the library.
    private static readonly (string Pattern, Regex? Marker)[] s_groups =
    [
        ("property.algebra.*", null),
        ("property.stateful.*", Stateful()),
        ("property.metamorphic.*", Metamorphic()),
        ("property.specification.*", Specification()),
        ("property.parallel.*", Parallel()),
        ("property.equality.*", Equality()),
        ("property.regression.*", Regression()),
        ("property.performance.*", Performance()),
    ];

    /// <summary>The libraries the test projects use, each with the mutator patterns its tests turn on.</summary>
    public static IReadOnlyList<TestLibraryMatch> Detect(IEnumerable<string> testProjects)
    {
        ArgumentNullException.ThrowIfNull(testProjects);
        var found = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (string project in testProjects)
        {
            string[] texts = 
            [
                .. new[] { ReadText(project) }.OfType<string>(),
                .. Sources(project).Select(ReadText).OfType<string>().Select(t => StringsAndComments().Replace(t, " ")),
            ];
            foreach (string library in (string[])["CsCheck", "FsCheck"])
            {
                if (texts.Any(t => t.Contains(library, StringComparison.Ordinal)))
                {
                    if (!found.TryGetValue(library, out HashSet<string>? patterns))
                    {
                        patterns = new(StringComparer.Ordinal);
                        found.Add(library, patterns);
                    }

                    patterns.UnionWith(s_groups.Where(g => g.Marker is null || texts.Any(g.Marker.IsMatch)).Select(g => g.Pattern));
                }
            }
        }

        return [.. found.OrderBy(f => f.Key, StringComparer.Ordinal).Select(f => new TestLibraryMatch(f.Key, [.. f.Value.Order(StringComparer.Ordinal)]))];
    }

    /// <summary>
    /// <paramref name="filter"/> with the mutators <paramref name="matches"/> turn on. A Basic mutation level asks for
    /// the fewest mutants, so it stays as it is.
    /// </summary>
    public static MutationFilter Include(MutationFilter filter, IReadOnlyList<TestLibraryMatch> matches)
    {
        ArgumentNullException.ThrowIfNull(filter);
        ArgumentNullException.ThrowIfNull(matches);
        return filter.Level == MutationLevel.Basic || matches.Count == 0
            ? filter
            : filter with { IncludeMutators = [.. filter.IncludeMutators, .. matches.SelectMany(m => m.Patterns).Distinct(StringComparer.Ordinal)] };
    }

    /// <summary>Whether the tests that turned on the mutators of <paramref name="filter"/> run threads of their own or measure time.</summary>
    public static bool HasThreadedTests(MutationFilter filter)
    {
        ArgumentNullException.ThrowIfNull(filter);
        return filter.IncludeMutators.Any(p => p is "property.parallel.*" or "property.performance.*");
    }

    // CsCheck's SampleModelBased and SampleParallel; FsCheck's state machines (Machine, Operation in 3.x, ICommandGenerator in 2.x).
    [GeneratedRegex(@"\bSampleModelBased\b|\bSampleParallel\b|\bSampleConcurrent\b|\bStateMachine\b|\bMachine<|\bObjectMachine\b|\bICommandGenerator\b|\bCommand<")]
    private static partial Regex Stateful();

    [GeneratedRegex(@"\bSampleMetamorphic\b|\bMetamorphic\b|[Mm]etamorphic")]
    private static partial Regex Metamorphic();

    [GeneratedRegex(@"\bSpec\s*\.\s*From\b|\bSampleModelBased\b|\bStateMachine\b|\bMachine<|\bObjectMachine\b|\bICommandGenerator\b")]
    private static partial Regex Specification();

    // FsCheck has no parallel runner of its own, so its tests start the threads or tasks themselves.
    [GeneratedRegex(@"\bSampleParallel\b|\bSampleConcurrent\b|\bParallel\s*\.\s*(For|ForEach|Invoke|ForAsync|ForEachAsync)\b|\bTask\s*\.\s*(Run|WhenAll|WaitAll)\b|\bnew Thread\b|\bAsync\.Parallel\b|\bThread\s*\(")]
    private static partial Regex Parallel();

    [GeneratedRegex(@"\.\s*Equality\b|\bGetHashCode\b|\bIEqualityComparer\b|\.\s*Equals\s*\(")]
    private static partial Regex Equality();

    [GeneratedRegex(@"\bCheck\s*\.\s*Hash\b")]
    private static partial Regex Regression();

    [GeneratedRegex(@"\bFaster(Async)?\b")]
    private static partial Regex Performance();

    // A project whose tests hold test code as data (as mutate.net's own do) does not use the libraries named in it.
    [GeneratedRegex("""
        "{3,}[\s\S]*?"{3,}|@"(?:[^"]|"")*"|"(?:\\.|[^"\\\r\n])*"|'(?:\\.|[^'\\\r\n])'|//[^\r\n]*|/\*[\s\S]*?\*/
        """)]
    private static partial Regex StringsAndComments();

    /// <summary>The C# and F# files below the project's folder; none when the folder does not exist.</summary>
    private static IEnumerable<string> Sources(string project)
    {
        string root = Path.GetDirectoryName(Path.GetFullPath(project))!;
        if (!Directory.Exists(root))
        {
            return [];
        }

        // Folders that cannot be read are left out (the default of IgnoreInaccessible).
        var options = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.None };
        var sources = new FileSystemEnumerable<string>(root, (ref FileSystemEntry entry) => entry.ToFullPath(), options)
        {
            ShouldIncludePredicate = (ref FileSystemEntry entry) =>
                !entry.IsDirectory && Path.GetExtension(entry.FileName.ToString()).ToLowerInvariant() is ".cs" or ".fs",
            ShouldRecursePredicate = (ref FileSystemEntry entry) =>
                !s_skippedDirectories.Contains(entry.FileName.ToString(), StringComparer.OrdinalIgnoreCase),
        };
        return [.. sources];
    }

    /// <summary>The text of a file; null when it cannot be read.</summary>
    private static string? ReadText(string file)
    {
        try
        {
            return File.ReadAllText(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
