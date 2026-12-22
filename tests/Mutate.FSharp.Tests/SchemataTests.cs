namespace MutateNet.FSharp.Tests;

/// <summary>How mutants are written into the source, and how compiler errors are traced back to them.</summary>
public sealed class SchemataTests
{
    private const string Is = FSharpSchemata.IsFunction;

    [Fact]
    public void Nested_mutants_share_one_line_and_keep_the_original_last()
    {
        const string source = "module M\nlet f a b = a + b * 2\n";
        List<FSharpCandidate> candidates = FSharpSchemata.Nestable(FinderTests.Find(source));
        List<(FSharpCandidate, int)> numbered = [.. candidates.Select((c, i) => (c, i + 1))];

        (string text, List<PlacedMutant> placed) = FSharpSchemata.Place(source, numbered);

        Assert.Equal(
            $"module M\nlet f a b = (if {Is} 1 then (a) - (b * 2) else a + (if {Is} 2 then (b) / (2) else b * (if {Is} 3 then 0 else 2)))\n",
            text);
        Assert.Equal(3, placed.Count);
        PlacedMutant inner = placed.Single(p => p.Id == 3);
        Assert.Equal("0", text[inner.CodeStart..inner.CodeEnd]);
        Assert.True(placed.Single(p => p.Id == 1).SiteStart < inner.SiteStart);
    }

    [Fact]
    public void Mutants_of_the_same_expression_chain_with_elif()
    {
        const string source = "module M\nlet f x = if x > 0 then 1 else 2\n";
        List<FSharpCandidate> candidates = [.. FSharpSchemata.Nestable(FinderTests.Find(source)).Where(c => c.Start == source.IndexOf("x > 0", StringComparison.Ordinal) && c.End - c.Start == 5)];

        (string text, _) = FSharpSchemata.Place(source, [.. candidates.Select((c, i) => (c, i + 1))]);

        Assert.Contains($"if (if {Is} 1 then true elif {Is} 2 then false elif {Is} 3 then not (x > 0) elif {Is} 4 then (x) >= (0) elif {Is} 5 then (x) <= (0) else x > 0) then 1 else 2", text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_statement_in_a_computation_expression_is_switched_without_parentheses()
    {
        const string source = "module M\nlet f (t: System.Threading.Tasks.Task) = task {\n    do! t\n    return 1 }\n";

        (string text, _) = FSharpSchemata.Place(source, [(FinderTests.Find(source, id => id == "statement.remove-expression").Single(), 1)]);

        // A parenthesized `do!` is not a statement of the computation expression (FS0792).
        Assert.Contains($"    if {Is} 1 then () else do! t\n    return 1", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Code_over_several_lines_moves_as_a_block()
    {
        const string source = "module M\nlet f x =\n    if x > 0 then\n        printfn \"a\"\n        printfn \"b\"\n";
        FSharpCandidate body = FinderTests.Find(source, id => id == "block.remove").Single();

        (string text, _) = FSharpSchemata.Place(source, [(body, 1)]);

        // Every line of the original keeps its place relative to the others.
        string[] lines = text.Split('\n');
        int a = Array.FindIndex(lines, l => l.Contains("printfn \"a\"", StringComparison.Ordinal));
        Assert.Equal(lines[a].IndexOf("printfn", StringComparison.Ordinal), lines[a + 1].IndexOf("printfn", StringComparison.Ordinal));
        Assert.Contains($"if {Is} 1 then", text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_match_arm_is_removed_by_its_guard()
    {
        const string source = "module M\nlet f x =\n    match x with\n    | 0 -> 1\n    | _ -> 2\n";

        (string text, _) = FSharpSchemata.Place(source, [(FinderTests.Find(source, id => id == "switch.remove-arm").Single(), 1)]);

        Assert.Contains($"| 0 when not ({Is} 1) -> 1", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Candidates_the_parser_rejects_are_found_by_halving()
    {
        List<FSharpCandidate> candidates = [.. Enumerable.Range(0, 20).Select(i => new FSharpCandidate(i, i + 1, "a", "", "x", "x", false))];
        int parses = 0;

        List<FSharpCandidate> kept = FSharpLanguageModule.Placeable(candidates, placed =>
        {
            parses++;
            return !placed.Any(p => p.Item1.Start is 3 or 17);
        });

        Assert.Equal(candidates.Where(c => c.Start is not (3 or 17)), kept);
        Assert.InRange(parses, 2, 20);
    }

    [Fact]
    public void Overlapping_candidates_are_dropped()
    {
        FSharpCandidate outer = new(0, 10, "a", "", "x", "x", false);
        FSharpCandidate overlapping = new(5, 15, "b", "", "y", "y", false);
        FSharpCandidate inner = new(2, 4, "c", "", "z", "z", false);

        Assert.Equal([outer, inner], FSharpSchemata.Nestable([overlapping, inner, outer]));
    }

    [Fact]
    public void Parses_fsc_errors()
    {
        const string output = """
            /work/src/Pricing.fs(34,106): error FS0001: The type 'string' does not support the operator '-'
            /work/src/Pricing.fs(3,1): warning FS0020: ignored
            C:\work\src\Calc.fs(2,5): error FS0039: The value 'x' is not defined.
            """;

        CompilerError[] errors = [.. FSharpLanguageModule.ParseErrors(output)];

        Assert.Equal(2, errors.Length);
        Assert.Equal(new CompilerError("/work/src/Pricing.fs", 34, 106, "FS0001: The type 'string' does not support the operator '-'"), errors[0]);
        Assert.Equal("C:\\work\\src\\Calc.fs", errors[1].File);
    }

    [Fact]
    public void Blames_the_mutant_whose_branch_holds_the_error_else_its_whole_switch()
    {
        string directory = Path.Combine(Path.GetTempPath(), "mutate-fsharp-tests", Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(directory);
        try
        {
            const string source = "module M\nlet f (a: string) b = a + b\n";
            List<FSharpCandidate> candidates = FSharpSchemata.Nestable(FinderTests.Find(source));
            (string text, List<PlacedMutant> placed) = FSharpSchemata.Place(source, [.. candidates.Select((c, i) => (c, i + 1))]);
            string path = Path.Combine(directory, "Test.fs");
            File.WriteAllText(path, text);
            var file = new SourceFile("/src/Test.fs", "Test.fs", path, source);
            var byPath = new Dictionary<string, (SourceFile, List<PlacedMutant>)> { [path] = (file, placed) };
            int column = text.IndexOf(" - ", StringComparison.Ordinal) - text.IndexOf("let f", StringComparison.Ordinal) + 2;

            Dictionary<int, string> blamed = FSharpLanguageModule.Blame([new CompilerError(path, 2, column, "FS0001: no -")], byPath, new Dictionary<int, string>());

            Assert.Equal([1], blamed.Keys);
            Assert.Contains("FS0001", blamed[1], StringComparison.Ordinal);

            // An error in the line but outside every switch blames the mutants on that line.
            Dictionary<int, string> line = FSharpLanguageModule.Blame([new CompilerError(path, 2, 1, "FS0010: layout")], byPath, new Dictionary<int, string>());
            Assert.Equal([1], line.Keys);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Control_module_is_sized_for_the_run()
    {
        string control = FSharpLanguageModule.ControlSource(42);

        Assert.Contains("let MutantCount = 42", control, StringComparison.Ordinal);
        Assert.Contains("module internal MutantControl", control, StringComparison.Ordinal);
        Assert.Contains("MUTATE_CONTROL_FILE", control, StringComparison.Ordinal);
    }
}
