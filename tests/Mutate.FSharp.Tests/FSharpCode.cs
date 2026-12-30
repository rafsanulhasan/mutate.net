using FSharp.Compiler.CodeAnalysis;
using FSharp.Compiler.Text;
using Microsoft.FSharp.Collections;
using Microsoft.FSharp.Control;
using MutateNet.Core;

namespace MutateNet.FSharp.Tests;

/// <summary>F# source in memory: parsed, type-checked and searched for mutants, as a run does.</summary>
internal static class FSharpCode
{
    private const string FilePath = "/src/Test.fs";

    public static FSharpChecker Checker { get; } = FSharpChecker.Create(null, null, null, null, null, null, null, null, null, null, null, null, null, null, null);

    /// <summary>The command line of a library that references the framework and FSharp.Core this test runs on.</summary>
    public static readonly string[] Options =
    [
        "--noframework", "--targetprofile:netcore", "--target:library", "--langversion:latest",
        .. ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Where(path => Path.GetFileName(path) is "FSharp.Core.dll" or "FSharp.Control.Reactive.dll" || Path.GetFileName(path).StartsWith("System.", StringComparison.Ordinal))
            .Select(path => "-r:" + path),
    ];

    private static readonly FSharpParsingOptions s_parsing =
        Checker.GetParsingOptionsFromCommandLineArgs(ListModule.OfSeq(new[] { FilePath }), ListModule.OfSeq(new[] { "--langversion:latest" }), null, null).Item1;

    public static FSharpParseFileResults Parse(string source) =>
        FSharpAsync.RunSynchronously(Checker.ParseFile(FilePath, SourceText.ofString(source), s_parsing, null, null), null, TestContext.Current.CancellationToken);

    /// <summary>The candidates in one file; <paramref name="typed"/> type-checks it first, as a run does.</summary>
    public static List<FSharpCandidate> Find(string source, Func<string, bool>? enabled = null, bool typed = false, IReadOnlyList<string>? ignoreMethods = null)
    {
        (FSharpParseFileResults parsed, FSharpSymbols symbols) = Analyze(source, typed);
        return FSharpMutantFinder.Find(parsed.ParseTree, source, symbols, enabled ?? FSharpMutators.Selection(MutationFilter.All), ignoreMethods);
    }

    /// <summary>What the attributes in one file leave out.</summary>
    public static (IReadOnlyList<MutantExclusion> Exclusions, IReadOnlyList<ExclusionProblem> Problems) Exclusions(string source)
    {
        (FSharpParseFileResults parsed, FSharpSymbols symbols) = Analyze(source, typed: true);
        return new AttributeExclusions(symbols).Find([("Test.fs", parsed.ParseTree)]);
    }

    private static (FSharpParseFileResults Parsed, FSharpSymbols Symbols) Analyze(string source, bool typed)
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        FSharpParseFileResults parsed = Parse(source);
        Assert.False(parsed.ParseHadErrors);
        FSharpSymbols symbols = FSharpSymbols.None;
        if (typed)
        {
            FSharpProjectOptions project = Checker.GetProjectOptionsFromCommandLineArgs("/src/Test.fsproj", [.. Options, FilePath], null, null, null);
            Tuple<FSharpParseFileResults, FSharpCheckFileAnswer> check = FSharpAsync.RunSynchronously(
                Checker.ParseAndCheckFileInProject(FilePath, 0, SourceText.ofString(source), project, null), null, cancellationToken);
            FSharpCheckFileResults results = Assert.IsType<FSharpCheckFileAnswer.Succeeded>(check.Item2).Item;
            Assert.Empty(results.Diagnostics.Where(d => d.Severity.IsError).Select(d => d.ToString()));
            symbols = new FSharpSymbols(results.GetAllUsesOfAllSymbolsInFile(null));
        }

        return (parsed, symbols);
    }

    /// <summary>
    /// Asserts every mutant of <paramref name="source"/> in order, one a line: <c>id: original -> replacement</c>, then
    /// <c>as code</c> where the placed code differs from what the reports show, how it is placed when it is not an
    /// expression, and <c>[once]</c> when it runs once per process. Line ends inside a mutant are written <c>\n</c>.
    /// </summary>
    /// <param name="mutators">The mutators to look at (<c>group.*</c>), or with <c>!</c> to leave out; none for all.</param>
    public static void HasMutants(string source, string expected, params string[] mutators) => HasMutants(source, expected, typed: true, mutators);

    /// <summary>The same without the type checker, as in a project that does not compile.</summary>
    public static void HasMutantsWithoutTypes(string source, string expected, params string[] mutators) => HasMutants(source, expected, typed: false, mutators);

    private static void HasMutants(string source, string expected, bool typed, string[] mutators)
    {
        source = source.ReplaceLineEndings("\n");
        string[] included = [.. mutators.Where(m => m[0] != '!')];
        string[] excluded = [.. mutators.Where(m => m[0] == '!').Select(m => m[1..])];
        bool Enabled(string id) => (included.Length == 0 || included.Any(p => MutatorProfiles.Matches(p, id))) && !excluded.Any(p => MutatorProfiles.Matches(p, id));

        string[] found = [.. Find(source, Enabled, typed).Select(c => Line(c, source))];

        Assert.Equal(expected.Length == 0 ? [] : expected.ReplaceLineEndings("\n").Split('\n'), found);
    }

    private static string Line(FSharpCandidate candidate, string source)
    {
        (int start, int end) = candidate.Shown ?? (candidate.Start, candidate.End);
        string line = $"{candidate.MutatorId}: {source[start..end]} -> {candidate.Replacement}"
            + (candidate.Code == candidate.Replacement ? "" : $" as {candidate.Code}")
            + candidate.Placement switch { FSharpPlacement.Statement => " [statement]", FSharpPlacement.Guard => " [guard]", _ => "" }
            + (candidate.RunsOncePerProcess ? " [once]" : "");
        return line.Replace("\n", "\\n", StringComparison.Ordinal);
    }
}
