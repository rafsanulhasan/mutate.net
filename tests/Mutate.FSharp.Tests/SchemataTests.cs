using MutateNet.Core;

namespace MutateNet.FSharp.Tests;

/// <summary>How mutants are written into the source, and how compiler errors are traced back to them.</summary>
public sealed class SchemataTests
{
    private const string Is = FSharpSchemata.IsFunction;

    [Fact]
    public void Nested_mutants_share_one_line_and_keep_the_original_last()
    {
        const string source = "module M\nlet f a b = a + b * 2\n";
        List<FSharpCandidate> candidates = FSharpSchemata.Nestable(FSharpCode.Find(source));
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
        List<FSharpCandidate> candidates = [.. FSharpSchemata.Nestable(FSharpCode.Find(source)).Where(c => c.Start == source.IndexOf("x > 0", StringComparison.Ordinal) && c.End - c.Start == 5)];

        (string text, _) = FSharpSchemata.Place(source, [.. candidates.Select((c, i) => (c, i + 1))]);

        Assert.Contains($"if (if {Is} 1 then true elif {Is} 2 then false elif {Is} 3 then not (x > 0) elif {Is} 4 then (x) >= (0) elif {Is} 5 then (x) <= (0) else x > 0) then 1 else 2", text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_statement_in_a_computation_expression_is_switched_without_parentheses()
    {
        const string source = "module M\nlet f (t: System.Threading.Tasks.Task) = task {\n    do! t\n    return 1 }\n";

        (string text, _) = FSharpSchemata.Place(source, [(FSharpCode.Find(source, id => id == "statement.remove-expression").Single(), 1)]);

        // A parenthesized `do!` is not a statement of the computation expression (FS0792).
        Assert.Contains($"    if {Is} 1 then () else do! t\n    return 1", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Code_over_several_lines_moves_as_a_block()
    {
        const string source = "module M\nlet f x =\n    if x > 0 then\n        printfn \"a\"\n        printfn \"b\"\n";
        FSharpCandidate body = FSharpCode.Find(source, id => id == "block.remove").Single();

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

        (string text, _) = FSharpSchemata.Place(source, [(FSharpCode.Find(source, id => id == "switch.remove-arm").Single(), 1)]);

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
            List<FSharpCandidate> candidates = FSharpSchemata.Nestable(FSharpCode.Find(source));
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

    [Theory]
    [InlineData(2, 28, new[] { 1 })] // in the branch of mutant 1
    [InlineData(2, 100, new[] { 2 })] // in the branch of mutant 2, inside of the original of 1
    [InlineData(2, 60, new[] { 1 })] // in the switch of 1, in no branch
    [InlineData(2, 1, new[] { 1, 2 })] // before the switches: every mutant of the line
    [InlineData(2, 0, new[] { 1, 2 })]
    [InlineData(3, 1, new[] { 3, 4 })]
    [InlineData(4, 1, new[] { 1, 2, 3, 4 })] // no mutant on the line: every mutant of the file
    [InlineData(1, 9, new[] { 1, 2, 3, 4 })]
    [InlineData(5, 1, new[] { 1, 2, 3, 4 })] // the empty last line
    [InlineData(6, 1, new int[0])] // past the end
    [InlineData(0, 1, new int[0])]
    public void Blames_the_innermost_mutants_around_an_error(int line, int column, int[] expected) =>
        WithPlaced(
            "module M\nlet f a b = a + b * 2\nlet g a b = a - b, a / b\nlet h = 1\n",
            (path, placed) =>
            {
                Dictionary<int, string> blamed = FSharpLanguageModule.Blame([new CompilerError(path, line, column, "FS0001: no")], placed, new Dictionary<int, string>());

                Assert.Equal(expected, blamed.Keys.Order());
                Assert.All(blamed.Values, reason => Assert.Equal($"Test.fs({line},{column}): error FS0001: no", reason));
            });

    [Fact]
    public void An_error_next_to_several_mutants_of_one_expression_blames_them_all() =>
        WithPlaced(
            "module M\nlet f a b = a ^^^ b\n",
            (path, placed) =>
            {
                int original = File.ReadAllText(path).IndexOf("else a", StringComparison.Ordinal) - "module M\n".Length + "else ".Length + 1;

                Assert.Equal([1, 2], FSharpLanguageModule.Blame([new CompilerError(path, 2, original, "FS0001: no")], placed, new Dictionary<int, string>()).Keys.Order());
            },
            "bit.*");

    [Fact]
    public void A_switch_and_its_branches_start_with_their_first_character_and_end_before_the_next() =>
        WithPlaced(
            "module M\nlet f a b = a ^^^ b, a &&& b\n",
            (path, placed) =>
            {
                int line = "module M\n".Length;
                PlacedMutant[] mutants = [.. Assert.Single(placed).Value.Placed.OrderBy(p => p.Id)];
                int[] Blamed(int at) => [.. FSharpLanguageModule.Blame([new CompilerError(path, 2, at - line + 1, "FS0001: no")], placed, new Dictionary<int, string>()).Keys.Order()];

                Assert.Equal([1, 2, 3], mutants.Select(m => m.Id));
                Assert.Equal([1, 2], Blamed(mutants[0].SiteStart));
                Assert.Equal([1, 2], Blamed(mutants[0].SiteEnd - 1));
                Assert.Equal([1, 2, 3], Blamed(mutants[0].SiteEnd));
                Assert.Equal([1, 2], Blamed(mutants[1].CodeStart - 1));
                Assert.Equal([2], Blamed(mutants[1].CodeStart));
                Assert.Equal([2], Blamed(mutants[1].CodeEnd - 1));
                Assert.Equal([1, 2], Blamed(mutants[1].CodeEnd));
            },
            "bit.*");

    [Fact]
    public void Skipped_mutants_and_other_files_are_not_blamed_and_the_first_error_counts() =>
        WithPlaced(
            "module M\nlet f a b = a + b\nlet g a b = a - b\n",
            (path, placed) =>
            {
                CompilerError[] errors = [new("/other/X.fs", 2, 1, "FS0001: other"), new(path, 9, 1, "FS0002: far"), new(path, 3, 1, "FS0003: first"), new(path, 4, 1, "FS0004: last")];

                Assert.Equal(
                    new Dictionary<int, string> { [2] = "Test.fs(3,1): error FS0003: first" },
                    FSharpLanguageModule.Blame(errors, placed, new Dictionary<int, string> { [1] = "" }));
            });

    [Fact]
    public void Whole_files_are_blamed_when_asked_for() =>
        WithPlaced(
            "module M\nlet f a b = a + b\nlet g a b = a - b\n",
            (path, placed) => Assert.Equal([1, 2], FSharpLanguageModule.Blame([new CompilerError(path, 2, 30, "FS0001: no")], placed, new Dictionary<int, string>(), wholeFiles: true).Keys.Order()));

    [Fact]
    public void A_file_without_mutants_has_nothing_to_blame() =>
        Assert.Empty(FSharpLanguageModule.Blame(
            [new CompilerError("/gone/Test.fs", 1, 1, "FS0001: no")],
            new Dictionary<string, (SourceFile, List<PlacedMutant>)> { [Path.GetFullPath("/gone/Test.fs")] = (new SourceFile("/src/Test.fs", "Test.fs", "/gone/Test.fs", ""), []) },
            new Dictionary<int, string>()));

    /// <summary>Places the operator mutants of a source in a file, numbered from 1.</summary>
    private static void WithPlaced(string source, Action<string, Dictionary<string, (SourceFile File, List<PlacedMutant> Placed)>> check, string mutators = "arith.*")
    {
        string directory = Directory.CreateTempSubdirectory("mutate-fsharp-").FullName;
        try
        {
            string path = Path.Combine(directory, "Test.fs");
            List<FSharpCandidate> candidates = FSharpSchemata.Nestable(FSharpCode.Find(source, id => MutatorProfiles.Matches(mutators, id)));
            (string text, List<PlacedMutant> placed) = FSharpSchemata.Place(source, [.. candidates.Select((c, i) => (c, i + 1))]);
            File.WriteAllText(path, text);
            check(path, new() { [path] = (new SourceFile("/src/Test.fs", "Test.fs", path, source), placed) });
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Theory]
    [InlineData("A.fs(1,2): error FS0001: a", 1, 2, "FS0001: a")]
    [InlineData("  A.fs(1,2-3,4): error FS0001: a", 1, 2, "FS0001: a")]
    [InlineData("A.fs(1,2,3,4) : error  FS0010: b  ", 1, 2, "FS0010: b")]
    [InlineData("A.fs(10,20): error FS1: b c: d\r\nnext", 10, 20, "FS1: b c: d")]
    public void Reads_every_form_of_fsc_errors(string output, int line, int column, string message) =>
        Assert.Equal(new CompilerError("A.fs", line, column, message), Assert.Single(FSharpLanguageModule.ParseErrors(output)));

    [Theory]
    [InlineData("A.cs(1,2): error FS0001: a")]
    [InlineData("A.fs(1): error FS0001: a")]
    [InlineData("A.fs(1,2): warning FS0001: a")]
    [InlineData("A.fs(1,2): error CS0001: a")]
    public void Other_output_is_not_an_fsc_error(string output) => Assert.Empty(FSharpLanguageModule.ParseErrors(output));

    [Fact]
    public void Errors_in_signature_files_are_errors_too() =>
        Assert.Equal("/a b/A.fsi", Assert.Single(FSharpLanguageModule.ParseErrors("/a b/A.fsi(1,2): error FS0001: a")).File);

    private static FSharpCandidate Candidate(int start, int end, string code = "x", FSharpPlacement placement = FSharpPlacement.Expression) =>
        new(start, end, "a", "", code, code, false) { Placement = placement };

    [Fact]
    public void Neighbours_and_changes_of_one_expression_nest()
    {
        FSharpCandidate first = Candidate(0, 5), second = Candidate(0, 5, "y"), inner = Candidate(3, 5), next = Candidate(5, 8), inNext = Candidate(5, 6), last = Candidate(7, 8);

        Assert.Equal([first, second, inner, next, inNext, last], FSharpSchemata.Nestable([last, inNext, next, inner, first, second]));
        Assert.Equal([first, next], FSharpSchemata.Nestable([first, Candidate(4, 6), next]));
    }

    [Fact]
    public void Neighbours_are_placed_side_by_side_and_children_inside()
    {
        (string text, List<PlacedMutant> placed) = FSharpSchemata.Place("ab cd", [(Candidate(3, 5, "z"), 3), (Candidate(0, 2), 1), (Candidate(1, 2, "y"), 2)]);

        Assert.Equal($"(if {Is} 1 then x else a(if {Is} 2 then y else b)) (if {Is} 3 then z else cd)", text);
        Assert.Equal([(1, "x"), (2, "y"), (3, "z")], placed.OrderBy(p => p.Id).Select(p => (p.Id, text[p.CodeStart..p.CodeEnd])));
        Assert.Equal([$"(if {Is} 2 then y else b)", $"(if {Is} 3 then z else cd)"], placed.Where(p => p.Id > 1).OrderBy(p => p.Id).Select(p => text[p.SiteStart..p.SiteEnd]));
    }

    [Fact]
    public void Arms_removed_at_one_place_share_a_guard()
    {
        (string text, List<PlacedMutant> placed) = FSharpSchemata.Place(
            "| 0 -> 1", [(Candidate(3, 3, "", FSharpPlacement.Guard), 1), (Candidate(3, 3, "", FSharpPlacement.Guard), 2)]);

        Assert.Equal($"| 0 when not ({Is} 1 || {Is} 2) -> 1", text);
        Assert.Equal([$"{Is} 1", $" || {Is} 2"], placed.Select(p => text[p.CodeStart..p.CodeEnd]));
    }

    [Fact]
    public void Lines_move_right_by_as_much_as_the_switch_needs()
    {
        const string source = "let f =\n  g\n\n   h\r\n\r\n  i";
        int start = source.IndexOf('g', StringComparison.Ordinal);

        (string text, _) = FSharpSchemata.Place(source, [(Candidate(start, source.Length, "x\n  y"), 1), (Candidate(source.Length - 1, source.Length, "z", FSharpPlacement.Statement), 2)]);

        Assert.Equal(
            $"let f =\n  (if {Is} 1 then\n       x\n       y\n   else\n       g\n\n        h\r\n\r\n       if {Is} 2 then z else i)",
            text);
    }

    [Fact]
    public void Code_on_the_first_line_of_a_file_can_be_switched_over_lines()
    {
        (string text, _) = FSharpSchemata.Place("a\nb", [(Candidate(0, 3), 1), (Candidate(0, 3, "y", FSharpPlacement.Statement), 2)]);

        Assert.Equal($"if {Is} 1 then\n    x\nelif {Is} 2 then\n    y\nelse\n    a\n    b", text);
    }

    [Fact]
    public void A_replacement_over_lines_puts_the_whole_switch_on_lines()
    {
        (string text, _) = FSharpSchemata.Place("\n ab", [(Candidate(2, 4, "x\n y"), 1)]);

        Assert.Equal($"\n (if {Is} 1 then\n      x\n      y\n  else\n      ab)", text);
    }

    [Fact]
    public void One_replacement_over_lines_puts_the_others_on_lines_too()
    {
        (string text, _) = FSharpSchemata.Place("ab", [(Candidate(0, 2), 1), (Candidate(0, 2, "y\nz"), 2)]);

        Assert.Equal($"(if {Is} 1 then\n     x\n elif {Is} 2 then\n     y\n     z\n else\n     ab)", text);
    }

    [Fact]
    public void The_column_of_a_switch_counts_from_its_own_line()
    {
        (string text, _) = FSharpSchemata.Place("a\nb\nc", [(Candidate(0, 1), 1), (Candidate(2, 5, "y"), 2)]);

        Assert.Equal($"(if {Is} 1 then x else a)\n(if {Is} 2 then\n     y\n else\n     b\n     c)", text);
    }

    [Fact]
    public void Neighbours_inside_of_a_switch_stay_inside()
    {
        (string text, List<PlacedMutant> placed) = FSharpSchemata.Place("abc", [(Candidate(0, 3), 1), (Candidate(0, 1, "y"), 2), (Candidate(1, 2, "z"), 3)]);

        Assert.Equal($"(if {Is} 1 then x else (if {Is} 2 then y else a)(if {Is} 3 then z else b)c)", text);
        Assert.Equal((0, text.Length), placed.Where(p => p.Id == 1).Select(p => (p.SiteStart, p.SiteEnd)).Single());
    }

    [Fact]
    public void Candidates_that_all_parse_need_one_parse_and_get_numbers_from_one()
    {
        List<FSharpCandidate> candidates = [Candidate(0, 1), Candidate(1, 2), Candidate(2, 3)];
        var parsed = new List<int[]>();

        List<FSharpCandidate> kept = FSharpLanguageModule.Placeable(candidates, placed =>
        {
            parsed.Add([.. placed.Select(p => p.Item2)]);
            return true;
        });

        Assert.Same(candidates, kept);
        Assert.Equal([1, 2, 3], Assert.Single(parsed));
        Assert.Empty(FSharpLanguageModule.Placeable([], _ => throw new InvalidOperationException("Nothing to parse.")));
    }

    [Fact]
    public void Halves_are_parsed_together_with_what_was_kept_and_single_ones_dropped()
    {
        List<FSharpCandidate> candidates = [.. Enumerable.Range(0, 5).Select(i => Candidate(i, i + 1))];
        var parsed = new List<string>();

        List<FSharpCandidate> kept = FSharpLanguageModule.Placeable(candidates, placed =>
        {
            parsed.Add(string.Concat(placed.Select(p => p.Item1.Start)));
            return !placed.Any(p => p.Item1.Start == 3);
        });

        Assert.Equal([0, 1, 2, 4], kept.Select(c => c.Start));
        Assert.Equal(["01234", "01", "01234", "012", "01234", "0123", "0124"], parsed);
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
