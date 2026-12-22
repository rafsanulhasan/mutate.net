using FSharp.Compiler.CodeAnalysis;
using FSharp.Compiler.Text;
using Microsoft.FSharp.Collections;
using Microsoft.FSharp.Control;
using MutateNet.Core;

namespace MutateNet.FSharp.Tests;

/// <summary>Which mutants the finder sees in F# source, and which it leaves alone.</summary>
public sealed class FinderTests
{
    private static readonly FSharpChecker s_checker = FSharpChecker.Create(null, null, null, null, null, null, null, null, null, null, null, null, null, null, null);

    // The command line of a library that references the framework and FSharp.Core this test runs on.
    private static readonly string[] s_references =
    [
        "--noframework", "--targetprofile:netcore", "--target:library", "--langversion:latest",
        .. ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Where(path => Path.GetFileName(path) is "FSharp.Core.dll" || Path.GetFileName(path).StartsWith("System.", StringComparison.Ordinal))
            .Select(path => "-r:" + path),
    ];

    /// <summary>The candidates in one file; <paramref name="typed"/> type-checks it first, as a run does.</summary>
    internal static List<FSharpCandidate> Find(string source, Func<string, bool>? enabled = null, bool typed = false)
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        const string file = "/src/Test.fs";
        FSharpParsingOptions options = s_checker.GetParsingOptionsFromCommandLineArgs(ListModule.OfSeq(new[] { file }), ListModule.OfSeq(new[] { "--langversion:latest" }), null, null).Item1;
        FSharpParseFileResults parsed = FSharpAsync.RunSynchronously(s_checker.ParseFile(file, SourceText.ofString(source), options, null, null), null, cancellationToken);
        Assert.False(parsed.ParseHadErrors);
        FSharpSymbols symbols = FSharpSymbols.None;
        if (typed)
        {
            FSharpProjectOptions project = s_checker.GetProjectOptionsFromCommandLineArgs("/src/Test.fsproj", [.. s_references, file], null, null, null);
            Tuple<FSharpParseFileResults, FSharpCheckFileAnswer> check = FSharpAsync.RunSynchronously(
                s_checker.ParseAndCheckFileInProject(file, 0, SourceText.ofString(source), project, null), null, cancellationToken);
            FSharpCheckFileResults results = Assert.IsType<FSharpCheckFileAnswer.Succeeded>(check.Item2).Item;
            Assert.DoesNotContain(results.Diagnostics, d => d.Severity.IsError);
            symbols = new FSharpSymbols(results.GetAllUsesOfAllSymbolsInFile(null));
        }

        return FSharpMutantFinder.Find(parsed.ParseTree, source, symbols, enabled ?? FSharpMutators.Selection(MutationFilter.All));
    }

    /// <summary>Every change of the default profile, or of all mutators, as <c>id: original -> replacement</c>.</summary>
    private static string[] Changes(string source, bool typed = false, bool all = false) =>
        [.. Find(source, all ? _ => true : null, typed).Select(c => $"{c.MutatorId}: {source[(c.Shown?.Start ?? c.Start)..(c.Shown?.End ?? c.End)]} -> {c.Replacement}")];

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
        Assert.Contains("conditional.to-true: not (x = -x) -> true", changes);
        Assert.Contains("conditional.to-false: not (x = -x) -> false", changes);
        // logic.remove-not is the same change.
        Assert.DoesNotContain(changes, c => c.StartsWith("conditional.negate", StringComparison.Ordinal));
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
            let call (b: System.Text.StringBuilder) = b.Append(value = "x")
            """;
        string[] changes = Changes(source);

        Assert.DoesNotContain(changes, c => c.Contains("\"fixed\"", StringComparison.Ordinal));
        Assert.DoesNotContain(changes, c => c.Contains("x + x", StringComparison.Ordinal));
        Assert.DoesNotContain(changes, c => c.Contains("%d", StringComparison.Ordinal));
        Assert.DoesNotContain(changes, c => c.StartsWith("arith.plus-to-minus: \"Hello, \" + name", StringComparison.Ordinal));
        Assert.DoesNotContain(changes, c => c.Contains("1 + 2", StringComparison.Ordinal));
        Assert.DoesNotContain(changes, c => c.StartsWith("eq.eq-to-ne: value = \"x\"", StringComparison.Ordinal));
        Assert.Contains("string.to-empty: \"Hello, \" -> \"\"", changes);
    }

    [Fact]
    public void Interpolated_strings_and_their_holes()
    {
        string[] changes = Changes("module M\nlet items n = $\"{n + 1} items\"\n");

        Assert.Contains("string.interpolated-to-empty: $\"{n + 1} items\" -> \"\"", changes);
        Assert.Contains("arith.plus-to-minus: n + 1 -> n - 1", changes);
    }

    [Fact]
    public void Statements_and_blocks_are_removed()
    {
        string[] changes = Changes(
            """
            module M
            let mutable total = 0
            let add (x: int) =
                if x < 0 then
                    invalidArg "x" "negative"
                total <- total + x
                printfn "%d" total
                x |> string |> ignore
            """,
            typed: true);

        Assert.Contains(changes, c => c.StartsWith("block.remove: if x < 0 then", StringComparison.Ordinal));
        // A body of one statement has its own mutant.
        Assert.DoesNotContain(changes, c => c.StartsWith("block.remove: invalidArg", StringComparison.Ordinal));
        Assert.Contains("statement.remove-throw: invalidArg \"x\" \"negative\" -> ()", changes);
        Assert.Contains("statement.remove-expression: total <- total + x -> ()", changes);
        Assert.Contains("statement.remove-void-call: printfn \"%d\" total -> ()", changes);
        Assert.Contains("statement.remove-expression: x |> string |> ignore -> ()", changes);
    }

    [Fact]
    public void Collection_functions_and_linq_swap_with_the_same_ids()
    {
        string[] changes = Changes(
            """
            module M
            open System.Linq
            let f (xs: int list) = List.head xs + (xs |> List.sumBy (fun x -> x))
            let g (xs: int list) = xs.First() + xs.Count()
            let h (xs: string list) = List.length xs + Seq.length xs
            """,
            typed: true);

        Assert.Contains("linq.first-to-last: List.head -> List.last", changes);
        Assert.Contains("linq.first-to-last: xs.First() -> xs.Last()", changes);
        Assert.Contains("linq.count-to-sum: xs.Count() -> xs.Sum()", changes);
        Assert.Contains(changes, c => c.StartsWith("linq.sum-to-max: List.sumBy ->", StringComparison.Ordinal));
        // Strings have no sum.
        Assert.DoesNotContain(changes, c => c.StartsWith("linq.count-to-sum: List.length", StringComparison.Ordinal) || c.StartsWith("linq.count-to-sum: Seq.length", StringComparison.Ordinal));
    }

    [Fact]
    public void Types_keep_out_changes_that_would_not_compile()
    {
        const string source = "module M\nlet join (a: string) b = a + b\nlet add (a: int) b = a + b\nlet name (a: string) b = a < b\n";

        Assert.Single(Changes(source, typed: true), c => c.StartsWith("arith.plus-to-minus", StringComparison.Ordinal));
        Assert.Equal(2, Changes(source).Count(c => c.StartsWith("arith.plus-to-minus", StringComparison.Ordinal)));
    }

    [Fact]
    public void Match_arms_get_a_guard_except_the_wildcard()
    {
        List<FSharpCandidate> arms = [.. Find("module M\nlet f x =\n    match x with\n    | 0 -> 1\n    | n when n > 3 -> 2\n    | _ -> 3\n", id => id == "switch.remove-arm")];

        Assert.Equal(2, arms.Count);
        Assert.Equal(FSharpPlacement.Guard, arms[0].Placement);
        // An arm that has a guard loses it to `false`.
        Assert.Equal("false", arms[1].Code);
    }

    [Fact]
    public void Queries_and_expression_trees_are_left_alone()
    {
        string[] changes = Changes(
            """
            module M
            open System.Linq
            let evens = query { for x in [ 1; 2 ] do where (x > 1); select x }
            let big (xs: IQueryable<int>) = xs.Where(fun x -> x > 5)
            """,
            typed: true);

        Assert.DoesNotContain(changes, c => c.StartsWith("rel.", StringComparison.Ordinal));
    }

    [Fact]
    public void ConfigureAwait_is_settled_by_a_helper_not_by_flipping_the_flag()
    {
        string[] changes = Changes(
            "module M\nopen System.Threading.Tasks\nlet f (t: Task) = task {\n    do! t.ConfigureAwait(false)\n    do! t.ConfigureAwait(true) }\n", typed: true);

        Assert.Contains(changes, c => c.StartsWith("async.configure-await-capture: t.ConfigureAwait(false)", StringComparison.Ordinal));
        Assert.Contains(changes, c => c.StartsWith("async.configure-await-release: t.ConfigureAwait(true)", StringComparison.Ordinal));
        Assert.DoesNotContain(changes, c => c.StartsWith("bool.", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("default", false)]
    [InlineData("strong", true)]
    public void The_strong_profile_adds_the_operator_matrix(string profile, bool found)
    {
        var filter = MutationFilter.All with { Profile = Enum.Parse<MutatorProfile>(profile, ignoreCase: true) };
        List<FSharpCandidate> candidates = Find("module M\nlet f (a: int) b = a < b\n", FSharpMutators.Selection(filter));

        Assert.Equal(found, candidates.Exists(c => c.MutatorId == "rel.lt-to-gt"));
        Assert.Contains(candidates, c => c.MutatorId == "rel.lt-to-le");
    }

    [Fact]
    public void Excluded_mutators_are_not_found()
    {
        List<FSharpCandidate> found = Find("module M\nlet f a b = a + b > 0\n", id => !MutatorProfiles.Matches("rel.*", id));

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
