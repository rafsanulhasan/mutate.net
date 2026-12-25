using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using MutateNet.Core;
using MutateNet.CSharp.Il;

namespace MutateNet.CSharp.Tests;

/// <summary>Compares every mutant of a source with a list of "id: original => replacement" lines.</summary>
internal static class MutantList
{
    /// <summary>
    /// Mutates and compiles <paramref name="source"/>, and expects exactly the lines of <paramref name="expected"/> for the
    /// mutators whose ids start with one of <paramref name="prefixes"/>, in order. A mutant that does not compile ends with
    /// the error's code. <paramref name="include"/> turns on opt-in mutators.
    /// <paramref name="libraries"/> holds a type of each package the source uses.
    /// </summary>
    public static void Check(string source, string[] prefixes, string[] include, string expected, LanguageVersion language = LanguageVersion.Preview, OutputKind output = OutputKind.DynamicallyLinkedLibrary, Type[]? libraries = null)
    {
        CSharpMutationResult result = TestCompiler.Mutate(
            TestCompiler.Compile(source, preprocessorSymbols: ["NETCOREAPP"], allowUnsafe: true, language: language, output: output, libraries: libraries),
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

    /// <summary>
    /// Mutates the IL of <paramref name="source"/> without source mutants, and expects exactly the lines of
    /// <paramref name="expected"/>, "line mutator: description", in order, without a warning.
    /// </summary>
    public static void CheckIl(string source, OptimizationLevel optimization, string expected)
    {
        CSharpMutationResult result = TestCompiler.Mutate(
            TestCompiler.Compile(source, optimization: optimization, allowUnsafe: true),
            new CSharpMutationOptions { IlMutation = IlMutationMode.All });

        Assert.Empty(result.UnresolvedErrors);
        Assert.Empty(result.Warnings);
        Assert.Equal(expected.ReplaceLineEndings("\n"), string.Join('\n', result.Mutants.Select(m =>
            $"{m.Location.StartLine} {m.MutatorId}: {m.Description}")));
        // The description holds both texts: at its start, or for a branch the names of the instructions at its end.
        Assert.All(result.Mutants, m => Assert.True(
            m.Description == $"{m.OriginalText} → {m.ReplacementText}"
            || m.Description.StartsWith($"{m.OriginalText} → {m.ReplacementText} (IL ", StringComparison.Ordinal)
            || m.Description.EndsWith($" (IL {m.OriginalText} → {m.ReplacementText})", StringComparison.Ordinal), $"{m.Description}: {m.OriginalText} → {m.ReplacementText}"));
    }

    /// <summary>
    /// Mutates and compiles <paramref name="source"/>, and expects exactly <paramref name="expected"/> as its placed code.
    /// The namespace and class of the runtime switch are left out there.
    /// </summary>
    public static void CheckPlaced(string source, string[] include, string expected)
    {
        CSharpMutationResult result = TestCompiler.Mutate(
            TestCompiler.Compile(source.ReplaceLineEndings("\n"), preprocessorSymbols: ["NETCOREAPP"], allowUnsafe: true),
            new CSharpMutationOptions { Filter = new MutationFilter { IncludeMutators = include } });

        Assert.Empty(result.UnresolvedErrors);
        Assert.DoesNotContain(result.Mutants, m => m.Status == MutantStatus.CompileError);
        Assert.Equal(expected.ReplaceLineEndings("\n"), result.Compilation.SyntaxTrees[0].ToString()
            .Replace("global::MutateNet.Runtime.MutantControl.", "", StringComparison.Ordinal)
            .Replace("global::MutateNet.Runtime.", "", StringComparison.Ordinal));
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
