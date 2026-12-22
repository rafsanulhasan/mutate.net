using FSharp.Compiler.CodeAnalysis;
using FSharp.Compiler.Text;
using Microsoft.FSharp.Collections;
using Microsoft.FSharp.Control;

namespace MutateNet.FSharp.Tests;

/// <summary>Which mutants the finder sees in F# source, and which it leaves alone.</summary>
public sealed class FinderTests
{
    private static readonly FSharpChecker s_checker = FSharpChecker.Create(null, null, null, null, null, null, null, null, null, null, null, null, null, null, null);

    internal static List<FSharpCandidate> Find(string source, Func<string, bool>? enabled = null)
    {
        const string file = "/src/Test.fs";
        FSharpParsingOptions options = s_checker.GetParsingOptionsFromCommandLineArgs(ListModule.OfSeq(new[] { file }), ListModule.OfSeq(new[] { "--langversion:latest" }), null, null).Item1;
        FSharpParseFileResults parsed = FSharpAsync.RunSynchronously(s_checker.ParseFile(file, SourceText.ofString(source), options, null, null), null, null);
        Assert.False(parsed.ParseHadErrors);
        return FSharpMutantFinder.Find(parsed.ParseTree, source, enabled ?? (_ => true));
    }

    private static string[] Changes(string source) =>
        [.. Find(source).Select(c => $"{c.MutatorId}: {source[c.Start..c.End]} -> {c.Replacement}")];

    [Fact]
    public void Arithmetic_relational_and_logical_operators()
    {
        string[] changes = Changes("module M\nlet f a b = a + b > a * b && a <> b\n");

        Assert.Contains("arith.plus-to-minus: a + b -> a - b", changes);
        Assert.Contains("arith.mul-to-div: a * b -> a / b", changes);
        Assert.Contains("rel.gt-to-ge: a + b > a * b -> a + b >= a * b", changes);
        Assert.Contains("rel.gt-to-le: a + b > a * b -> a + b <= a * b", changes);
        Assert.Contains("eq.ne-to-eq: a <> b -> a = b", changes);
        Assert.Contains("logic.and-to-or: a + b > a * b && a <> b -> a + b > a * b || a <> b", changes);
    }

    [Fact]
    public void Operands_are_parenthesized_in_the_placed_code()
    {
        FSharpCandidate candidate = Assert.Single(Find("module M\nlet f a b = a - b\n"));

        Assert.Equal("(a) + (b)", candidate.Code);
        Assert.Equal("a + b", candidate.Replacement);
    }

    [Fact]
    public void Unary_minus_not_and_literals()
    {
        string[] changes = Changes("module M\nlet f x = if not (x = -x) then true else false\nlet s = \"text\"\nlet e = \"\"\nlet n = 42L\nlet z = 0.0\n");

        Assert.Contains("logic.remove-not: not (x = -x) -> (x = -x)", changes);
        Assert.Contains("unary.remove-negate: -x -> x", changes);
        Assert.Contains("bool.true-to-false: true -> false", changes);
        Assert.Contains("bool.false-to-true: false -> true", changes);
        Assert.Contains("conditional.negate: not (x = -x) -> not (not (x = -x))", changes);
        Assert.Contains("string.to-empty: \"text\" -> \"\"", changes);
        Assert.Contains("string.empty-to-filled: \"\" -> \"mutate.net\"", changes);
        Assert.Contains("number.to-zero: 42L -> 0L", changes);
        Assert.Contains("number.zero-to-one: 0.0 -> 1.0", changes);
    }

    [Fact]
    public void Collections_become_empty()
    {
        string[] changes = Changes("module M\nlet xs = [ 1; 2 ]\nlet ys = [| 1 |]\nlet first (a: int array) = a[0]\n");

        Assert.Contains("collection.list-to-empty: [ 1; 2 ] -> []", changes);
        Assert.Contains("collection.array-to-empty: [| 1 |] -> [||]", changes);
        // a[0] indexes: [0] is not a list.
        Assert.DoesNotContain(changes, c => c.StartsWith("collection.list-to-empty: [0]", StringComparison.Ordinal));
    }

    [Fact]
    public void Module_values_run_once_per_process_and_functions_do_not()
    {
        List<FSharpCandidate> found = Find("module M\nlet limit = 10\nlet f x = x + 1\nlet g = fun x -> x * 2\n");

        Assert.True(found.Single(c => c.Replacement == "0" && c.Start < 30).RunsOncePerProcess);
        Assert.False(found.Single(c => c.MutatorId == "arith.plus-to-minus").RunsOncePerProcess);
        Assert.False(found.Single(c => c.MutatorId == "arith.mul-to-div").RunsOncePerProcess);
    }

    [Fact]
    public void Static_class_values_run_once_per_process()
    {
        const string source = "module M\ntype C() =\n    static let origin = 7\n    let offset = 8\n    static member val Scale = 9 with get, set\n    member _.Value = origin + offset\n";
        List<FSharpCandidate> found = Find(source);
        bool Once(string literal) => found.Single(c => c.Start == source.IndexOf(literal, StringComparison.Ordinal)).RunsOncePerProcess;

        Assert.True(Once("7"));
        Assert.True(Once("9"));
        Assert.False(Once("8"));
    }

    [Fact]
    public void Leaves_alone_what_cannot_change()
    {
        string source = """
            module M
            [<Literal>]
            let Name = "fixed"
            let inline twice x = x + x
            let show n = sprintf "%d items" n
            let fail n = failwithf "bad %d" n
            let greet (name: string) = "Hello, " + name
            let quoted = <@ 1 + 2 @>
            let interpolated n = $"{n + 1} items"
            let call (b: System.Text.StringBuilder) = b.Append(value = "x")
            let multi a b =
                a +
                    b
            """;
        string[] changes = Changes(source);

        Assert.DoesNotContain(changes, c => c.Contains("\"fixed\"", StringComparison.Ordinal));
        Assert.DoesNotContain(changes, c => c.Contains("x + x", StringComparison.Ordinal));
        Assert.DoesNotContain(changes, c => c.Contains("%d", StringComparison.Ordinal));
        Assert.DoesNotContain(changes, c => c.StartsWith("arith.plus-to-minus: \"Hello, \" + name", StringComparison.Ordinal));
        Assert.DoesNotContain(changes, c => c.Contains("1 + 2", StringComparison.Ordinal));
        Assert.DoesNotContain(changes, c => c.Contains("n + 1", StringComparison.Ordinal));
        Assert.DoesNotContain(changes, c => c.StartsWith("eq.eq-to-ne: value = \"x\"", StringComparison.Ordinal));
        Assert.DoesNotContain(changes, c => c.StartsWith("arith.plus-to-minus: a +", StringComparison.Ordinal));
        Assert.Contains("string.to-empty: \"Hello, \" -> \"\"", changes);
    }

    [Fact]
    public void Excluded_mutators_are_not_found()
    {
        List<FSharpCandidate> found = Find("module M\nlet f a b = a + b > 0\n", id => !FSharpLanguageModule.MutatorMatches("rel.*", id));

        Assert.DoesNotContain(found, c => c.MutatorId.StartsWith("rel.", StringComparison.Ordinal));
        Assert.Contains(found, c => c.MutatorId == "arith.plus-to-minus");
    }

    [Fact]
    public void Every_mutator_found_is_listed()
    {
        string source = "module M\nlet f a b = if not (a + b > 0 && a = -b) then [ \"x\"; \"\" ] else [||] |> Array.toList\nlet g = [| 1 |]\n";
        HashSet<string> listed = [.. FSharpMutators.All.Select(m => m.Id)];

        Assert.All(Find(source), c => Assert.Contains(c.MutatorId, listed));
    }
}
