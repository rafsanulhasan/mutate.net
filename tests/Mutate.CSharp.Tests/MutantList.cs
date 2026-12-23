using MutateNet.Core;

namespace MutateNet.CSharp.Tests;

/// <summary>Compares every mutant of a source with a list of "id: original => replacement" lines.</summary>
internal static class MutantList
{
    /// <summary>
    /// Mutates and compiles <paramref name="source"/>, and expects exactly the lines of <paramref name="expected"/> for the
    /// mutators whose ids start with one of <paramref name="prefixes"/>, in order. A mutant that does not compile ends with
    /// the error's code. <paramref name="include"/> turns on opt-in mutators.
    /// </summary>
    public static void Check(string source, string[] prefixes, string[] include, string expected)
    {
        CSharpMutationResult result = TestCompiler.Mutate(
            TestCompiler.Compile(source, preprocessorSymbols: ["NETCOREAPP"], allowUnsafe: true),
            new CSharpMutationOptions { Filter = new MutationFilter { IncludeMutators = include } });

        Assert.Empty(result.UnresolvedErrors);
        Assert.Equal(expected.ReplaceLineEndings("\n"), string.Join('\n', Of(result, prefixes)));
    }

    /// <summary>
    /// Mutates and compiles <paramref name="source"/>, and expects exactly the lines of <paramref name="expected"/>, "line
    /// filter mutator: original => replacement", for the mutants the equivalent-mutant filters drop, in order.
    /// </summary>
    public static void CheckEquivalent(string source, string expected)
    {
        CSharpMutationResult result = TestCompiler.Mutate(source);

        Assert.Empty(result.UnresolvedErrors);
        Assert.Equal(expected.ReplaceLineEndings("\n"), string.Join('\n', result.EquivalentMutants.Select(m =>
            $"{m.Line} {m.FilterId["equivalent.".Length..]} {m.MutatorId}: {OneLine(m.OriginalText)} => {OneLine(m.ReplacementText)}")));
    }

    /// <summary>The mutants of <paramref name="result"/> as lines.</summary>
    public static IEnumerable<string> Of(CSharpMutationResult result, params string[] prefixes) =>
        result.Mutants
            .Where(m => prefixes.Length == 0 || prefixes.Any(p => m.MutatorId.StartsWith(p, StringComparison.Ordinal)))
            .Select(Line);

    public static string Line(Mutant mutant) =>
        $"{mutant.MutatorId}: {OneLine(mutant.OriginalText)} => {OneLine(mutant.ReplacementText)}"
        + (mutant.Status == MutantStatus.CompileError ? $" [{mutant.StatusReason!.Split(':')[0]}]" : "");

    /// <summary>The text on one line, with one space where it had white space.</summary>
    public static string OneLine(string text) => string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
