using MutateNet.Core;
using MutateNet.Testing;

namespace MutateNet.Tree.Tests;

/// <summary>Which mutants are left out for which compiler errors.</summary>
public sealed class TreeBuildTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("mutate-tree-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static Mutant Mutant(int id, bool once = false) => new()
    {
        Id = id,
        Key = new MutantKey((UInt128)id),
        MutatorId = "arith.plus-to-minus",
        Description = "",
        FilePath = "a.c",
        Location = new SourceLocation(1, 1, 1, 2, 0, 1),
        OriginalText = "a + b",
        ReplacementText = "a - b",
        RunsOncePerProcess = once,
    };

    //                            0         1         2         3
    //                            0123456789012345678901234567890123456789
    private const string Text = "f( AA BB )\ng( CC )\nLIMIT = DD\n";

    /// <summary>Mutants 1 and 2 in a site of the first function, 3 in the second, 4 in a value set once.</summary>
    private TreeOutput Output()
    {
        File.WriteAllText(Path.Combine(_root, "a.c"), Text);
        File.WriteAllText(Path.Combine(_root, "b.c"), "case LIMIT:\ncase OTHER:\n");
        return new TreeOutput(
            [Mutant(1), Mutant(2), Mutant(3), Mutant(4, once: true), Mutant(5, once: true)],
            [],
            [],
            new Dictionary<string, IReadOnlyList<PlacedMutant>>
            {
                ["a.c"] = [new(1, 3..5, 2..9, 0..10), new(2, 6..8, 2..9, 0..10), new(3, 14..16, 13..17, 11..18), new(4, 27..29, 27..29, 19..29)],
                ["b.c"] = [new(5, 0..0, 0..0, 12..22)],
            });
    }

    private int[] Blamed(params SourceError[] errors) => [.. TreeBuild.Blame(errors, Output(), _root).Keys.Order()];

    [Fact]
    public void An_error_in_a_mutants_code_is_that_mutants() => Assert.Equal([1], Blamed(new SourceError("a.c", 1, 5, "x")));

    [Fact]
    public void An_error_beside_the_mutants_of_a_site_is_all_of_theirs() => Assert.Equal([1, 2], Blamed(new SourceError("a.c", 1, 6, "x")));

    [Fact]
    public void Without_a_column_the_mutants_of_the_line_go() => Assert.Equal([3], Blamed(new SourceError("a.c", 2, 0, "x")));

    [Fact]
    public void Elsewhere_in_a_function_all_its_mutants_go() => Assert.Equal([1, 2], Blamed(new SourceError("a.c", 1, 1, "x")));

    [Fact]
    public void A_certain_blame_spares_the_rest() =>
        Assert.Equal([1], Blamed(new SourceError("a.c", 1, 1, "x"), new SourceError("a.c", 1, 4, "x")));

    [Fact]
    public void Without_a_place_the_files_mutants_go() => Assert.Equal([1, 2, 3, 4], Blamed(new SourceError("a.c", 0, 0, "x")));

    [Fact]
    public void A_missing_constant_is_blamed_on_the_value_the_line_names()
    {
        Dictionary<int, string> blamed = TreeBuild.Blame([new SourceError("b.c", 1, 6, "constant expression required")], Output(), _root);

        Assert.Equal((4, "b.c: constant expression required"), (Assert.Single(blamed).Key, blamed[4]));
    }

    [Fact]
    public void An_error_in_an_unknown_file_is_blamed_on_values_set_once() => Assert.Equal([4, 5], Blamed(new SourceError("c.c", 1, 1, "x")));

    [Fact]
    public void No_errors_blame_nobody() => Assert.Empty(Blamed());

    [Fact]
    public void A_mutants_reason_has_no_position_of_the_instrumented_file()
    {
        var error = new SourceError("a.c", 7, 3, "no match");

        Assert.Equal(("no match", "a.c: no match", "a.c:7:3: no match"), (error.Reason(near: true), error.Reason(near: false), error.ToString()));
    }

    [Fact]
    public void The_tail_of_a_long_text_is_where_the_error_is()
    {
        string tail = TreeBuild.Tail(new string('a', 5000) + "end\n");

        Assert.Equal(3003, tail.Length);
        Assert.StartsWith("...a", tail, StringComparison.Ordinal);
        Assert.EndsWith("aend", tail, StringComparison.Ordinal);
        Assert.Equal("short", TreeBuild.Tail(" short\n"));
    }

    [Fact]
    public void A_copy_leaves_out_what_the_project_does_not_need()
    {
        string from = Path.Combine(_root, "from");
        foreach (string file in (string[])["a.txt", "src/b.txt", ".git/c.txt", "out/d.txt", "skip/e.txt", ".mutate/f.txt"])
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(from, file))!);
            File.WriteAllText(Path.Combine(from, file), file);
        }

        string to = Path.Combine(_root, "to");
        TreeBuild.Copy(from, to, Path.Combine(from, "out"), new HashSet<string> { "skip" });

        Assert.Equal(["a.txt", "src/b.txt"], Directory.GetFiles(to, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(to, f).Replace('\\', '/')).Order());
    }

    [Fact]
    public async Task Builds_again_without_the_mutants_that_do_not_compile()
    {
        File.WriteAllText(Path.Combine(_root, "calc.c"), "int add(int a, int b) { return a + b; }\n");
        string sandbox = Path.Combine(_root, "out");
        int builds = 0;
        TreeOutput output = await TreeBuild.RunAsync(
            Engine(),
            new TreeInstrumentation("c", _root, sandbox, ["calc.c"], MutationFilter.All),
            (placed, _) =>
            {
                string text = File.ReadAllText(Path.Combine(sandbox, "calc.c"));
                int at = text.IndexOf("a - b", StringComparison.Ordinal);
                builds++;
                return Task.FromResult(at < 0
                    ? CompileOutcome.Success
                    : new CompileOutcome(false, [new SourceError("calc.c", text[..at].Count(c => c == '\n') + 1, at - text.LastIndexOf('\n', at), "no minus")], ""));
            },
            new PhaseTimings(),
            TestContext.Current.CancellationToken);

        Assert.Equal(2, builds);
        Assert.Empty(output.Errors);
        Assert.Equal((MutantStatus.CompileError, "no minus"), output.Mutants.Where(m => m.ReplacementText == "a - b").Select(m => (m.Status, m.StatusReason)).Single());
        Assert.Equal(MutantStatus.Pending, output.Mutants.Single(m => m.MutatorId == "return.to-zero").Status);
    }

    [Fact]
    public async Task An_error_no_mutant_explains_stops_the_build()
    {
        File.WriteAllText(Path.Combine(_root, "calc.c"), "int add(int a, int b) { return a + b; }\n");

        TreeOutput output = await TreeBuild.RunAsync(
            Engine(),
            new TreeInstrumentation("c", _root, Path.Combine(_root, "out"), ["calc.c"], MutationFilter.All),
            (_, _) => Task.FromResult(new CompileOutcome(false, [], "no compiler")),
            new PhaseTimings(),
            TestContext.Current.CancellationToken);

        Assert.Equal(["The mutated project does not compile, and the errors are not in a mutant:", "no compiler"], output.Errors);
    }

    [Fact]
    public void An_error_past_a_line_or_a_file_is_the_whole_members()
    {
        Assert.Multiple(
            () => Blamed(new SourceError("a.c", 3, 1, "x")).ShouldBe([4]), // the last line, up to the end of the text
            () => Blamed(new SourceError("a.c", 5, 1, "x")).ShouldBe([1, 2, 3, 4]), // there is no such line
            () => Blamed(new SourceError("a.c", 2, 2, "x")).ShouldBe([3]), // behind the member before it
            () => Blamed(new SourceError("a.c", 1, 1, "x"), new SourceError("a.c", 2, 1, "x")).ShouldBe([1, 2, 3]));
    }

    [Fact]
    public void Errors_elsewhere_do_not_hide_the_one_in_a_mutant()
    {
        Blamed(new SourceError("c.c", 1, 1, "x"), new SourceError("a.c", 9, 1, "x"), new SourceError("a.c", 1, 4, "x")).ShouldBe([1]);
        Dictionary<int, string> blamed = TreeBuild.Blame([new SourceError("a.c", 1, 6, "near"), new SourceError("a.c", 1, 1, "far")], Output(), _root);
        Assert.Multiple(
            () => (blamed[1], blamed[2]).ShouldBe(("near", "near")),
            () => TreeBuild.Blame([new SourceError("a.c", 1, 1, "far")], Output(), _root)[1].ShouldBe("a.c: far"),
            () => TreeBuild.Blame([new SourceError("c.c", 1, 1, "lost")], Output(), _root)[4].ShouldBe("c.c: lost"));
    }

    [Fact]
    public void Without_a_column_only_the_mutants_on_the_line_go()
    {
        Assert.Multiple(
            () => Blamed(new SourceError("a.c", 1, 0, "x")).ShouldBe([1, 2]),
            () => Blamed(new SourceError("a.c", 3, 0, "x")).ShouldBe([4]));
    }

    [Fact]
    public void The_words_of_every_error_line_name_the_constant()
    {
        Blamed(new SourceError("b.c", 1, 0, "A Constant is needed"), new SourceError("", 1, 0, "constant"), new SourceError("b.c", 0, 0, "constant"), new SourceError("b.c", 9, 0, "constant"), new SourceError("no.c", 1, 0, "constant")).ShouldBe([4]);
        Dictionary<int, string> first = TreeBuild.Blame([new SourceError("b.c", 1, 0, "constant one"), new SourceError("b.c", 1, 0, "constant two")], Output(), _root);
        Assert.Multiple(
            () => first[4].ShouldBe("b.c: constant one"),
            // No name on the line is one of a value: every value set once may be it.
            () => Blamed(new SourceError("", 0, 0, "constant")).ShouldBe([4, 5]));
    }

    [Theory]
    [InlineData("static")]
    [InlineData("final")]
    [InlineData("public")]
    [InlineData("private")]
    [InlineData("protected")]
    [InlineData("int")]
    [InlineData("long")]
    [InlineData("case")]
    [InlineData("String")]
    [InlineData("mutatenet")]
    [InlineData("Switch")]
    [InlineData("on")]
    [InlineData("char")]
    [InlineData("short")]
    [InlineData("byte")]
    [InlineData("boolean")]
    [InlineData("true")]
    [InlineData("false")]
    public void Keywords_name_no_constant(string word)
    {
        File.WriteAllText(Path.Combine(_root, "v.c"), $"{word} ONE = 1\n{word} TWO = 2\n");
        File.WriteAllText(Path.Combine(_root, "use.c"), $"{word} TWO:");
        int line = word.Length + 9;
        var output = new TreeOutput([Mutant(1, once: true), Mutant(2, once: true)], [], [], new Dictionary<string, IReadOnlyList<PlacedMutant>>
        {
            ["v.c"] = [new(1, 0..0, 0..0, 0..(line - 1)), new(2, 0..0, 0..0, line..(line + line - 1))],
        });

        TreeBuild.Blame([new SourceError("use.c", 1, 0, "constant")], output, _root).Keys.ShouldBe([2]);
    }

    [Fact]
    public async Task Every_build_is_timed_and_ends_in_the_errors_or_the_mutants()
    {
        TreeOutput output = Output();
        var caller = new CallersContext();
        var timings = new PhaseTimings();
        var skips = new List<string>();
        int builds = 0;

        TreeOutput built = await caller.CheckAsync(() => TreeBuild.RunAsync(
            (skip, _) =>
            {
                skips.Add(string.Join(',', skip));
                return CallersContext.Unfinished(output);
            },
            _root,
            (_, _) => CallersContext.Unfinished(++builds == 1 ? new CompileOutcome(false, [new SourceError("a.c", 2, 4, "bad")], "") : CompileOutcome.Success),
            timings,
            TestContext.Current.CancellationToken));

        Assert.Multiple(
            () => built.ShouldBeSameAs(output),
            () => skips.ShouldBe(["", "3"]),
            () => timings.Phases.Select(p => p.Key).ShouldBe(["analyze", "compile", "analyze 2", "compile 2"]),
            () => built.Mutants.Where(m => m.Status == MutantStatus.CompileError).Select(m => m.Id).ShouldBe([3]),
            () => (CompileOutcome.Success.Errors.Count, CompileOutcome.Success.Output).ShouldBe((0, "")));
    }

    [Fact]
    public async Task It_gives_up_after_25_builds_and_shows_ten_errors()
    {
        TreeOutput output = Output();
        int builds = 0;
        Task<TreeOutput> Run(Func<SourceError[]> errors) => TreeBuild.RunAsync(
            (_, _) => Task.FromResult(output), _root,
            (_, _) =>
            {
                builds++;
                return Task.FromResult(new CompileOutcome(false, errors(), "all output"));
            },
            new PhaseTimings(), TestContext.Current.CancellationToken);

        (await Run(() => [new SourceError("a.c", 1, 4, "again")])).Errors.ShouldBe(["The mutated project does not compile, and the errors are not in a mutant:", "a.c:1:4: again"]);
        builds.ShouldBe(25);

        output = output with { Mutants = [], Placed = new Dictionary<string, IReadOnlyList<PlacedMutant>>() };
        (await Run(() => [.. Enumerable.Range(1, 12).Select(i => new SourceError("x.c", i, 1, "no"))])).Errors.Skip(1).ShouldBe(Enumerable.Range(1, 10).Select(i => $"x.c:{i}:1: no"));
        builds.ShouldBe(26);

        output = output with { Errors = ["cannot read a.c"] };
        (await Run(() => [])).Errors.ShouldBe(["cannot read a.c"]);
        builds.ShouldBe(26);
    }

    [Fact]
    public async Task Arguments_are_needed()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        Func<TreeOutput, CancellationToken, Task<CompileOutcome>> compile = (_, _) => Task.FromResult(CompileOutcome.Success);
        Func<IReadOnlyCollection<int>, CancellationToken, Task<TreeOutput>> instrument = (_, _) => Task.FromResult(Output());
        (await Should.ThrowAsync<ArgumentNullException>(() => TreeBuild.RunAsync(null!, new TreeInstrumentation("c", _root, _root, [], MutationFilter.All), compile, new PhaseTimings(), token))).ParamName.ShouldBe("engine");
        (await Should.ThrowAsync<ArgumentNullException>(() => TreeBuild.RunAsync(new TreeEngine("x"), null!, compile, new PhaseTimings(), token))).ParamName.ShouldBe("what");
        (await Should.ThrowAsync<ArgumentNullException>(() => TreeBuild.RunAsync((Func<IReadOnlyCollection<int>, CancellationToken, Task<TreeOutput>>)null!, _root, compile, new PhaseTimings(), token))).ParamName.ShouldBe("instrument");
        (await Should.ThrowAsync<ArgumentNullException>(() => TreeBuild.RunAsync(instrument, _root, null!, new PhaseTimings(), token))).ParamName.ShouldBe("compile");
        (await Should.ThrowAsync<ArgumentNullException>(() => TreeBuild.RunAsync(instrument, _root, compile, null!, token))).ParamName.ShouldBe("timings");
        Assert.Multiple(
            () => Should.Throw<ArgumentNullException>(() => TreeBuild.Tail(null!)).ParamName.ShouldBe("text"),
            () => Should.Throw<ArgumentNullException>(() => TreeBuild.Copy(_root, _root, _root, null!)).ParamName.ShouldBe("without"));
    }

    [Fact]
    public void Output_of_3000_characters_is_shown_whole() => TreeBuild.Tail(new string('a', 3000)).ShouldBe(new string('a', 3000));

    [Fact]
    public void A_copy_follows_links_and_leaves_out_broken_ones()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Links need a right that a Windows user may not have.");
        string from = Path.Combine(_root, "from");
        string to = Path.Combine(_root, "to");
        Directory.CreateDirectory(from);
        Directory.CreateDirectory(to);
        File.WriteAllText(Path.Combine(from, "a.txt"), "new");
        File.WriteAllText(Path.Combine(to, "a.txt"), "old");
        File.CreateSymbolicLink(Path.Combine(from, "link.txt"), "a.txt");
        File.CreateSymbolicLink(Path.Combine(from, "link-to-link.txt"), "link.txt");
        File.CreateSymbolicLink(Path.Combine(from, "broken.txt"), "gone.txt");
        File.CreateSymbolicLink(Path.Combine(from, "link-to-broken.txt"), "broken.txt");

        TreeBuild.Copy(from, to, Path.Combine(from, "out"), new HashSet<string>());

        Assert.Multiple(
            () => Directory.GetFiles(to).Select(Path.GetFileName).Order(StringComparer.Ordinal).ShouldBe(["a.txt", "link-to-link.txt", "link.txt"]),
            () => Assert.All(Directory.GetFiles(to), f => File.ReadAllText(f).ShouldBe("new")));
    }

    [Fact]
    public void A_failed_build_has_its_projects_name_and_no_mutants()
    {
        MutationBuildResult failed = TreeBuild.Failed("php", Path.Combine(_root, "shop", "composer.json"), new PhaseTimings(), ["why"]);

        Assert.Multiple(
            () => (failed.ProjectName, failed.Language, failed.Mutants.Count).ShouldBe(("shop", "php", 0)),
            () => failed.Errors.ShouldBe(["why"]));
    }

    private static TreeEngine Engine()
    {
        try
        {
            return TreeEngine.Locate();
        }
        catch (InvalidOperationException ex)
        {
            Assert.Skip(ex.Message);
            throw;
        }
    }

    private int[] BlamedIn(string text, PlacedMutant[] placed, params SourceError[] errors)
    {
        File.WriteAllText(Path.Combine(_root, "t.c"), text);
        var output = new TreeOutput([.. placed.Select(p => Mutant(p.Id))], [], [], new Dictionary<string, IReadOnlyList<PlacedMutant>> { ["t.c"] = placed });
        return [.. TreeBuild.Blame(errors, output, _root).Keys.Order()];
    }

    [Fact]
    public void The_last_line_needs_no_line_end() =>
        BlamedIn("a\nb + c", [new(1, 0..1, 0..1, 0..7), new(2, 2..3, 2..7, 0..7)], new SourceError("t.c", 2, 1, "x")).ShouldBe([2]);

    [Fact]
    public void Without_a_column_every_mutant_that_touches_the_line_goes()
    {
        //                 0123 4567 8901
        const string text = "aaa\nbbb\nccc\n";
        PlacedMutant[] placed = [new(1, 1..5, 1..5, 0..12), new(2, 5..6, 5..6, 0..12), new(3, 8..9, 8..9, 0..12), new(4, 0..4, 0..4, 0..12)];

        // 1 goes over the line end; 3 starts and 4 ends where the line does.
        BlamedIn(text, placed, new SourceError("t.c", 2, 0, "x")).ShouldBe([1, 2]);
    }

    [Fact]
    public void Of_mutants_in_each_other_the_smallest_goes() =>
        BlamedIn("0123456789", [new(1, 0..10, 0..10, 0..10), new(2, 6..9, 6..9, 0..10)], new SourceError("t.c", 1, 8, "x")).ShouldBe([2]);

    [Fact]
    public void A_function_that_ends_before_the_line_is_not_blamed() =>
        BlamedIn("aaa\nbbb\n", [new(1, 0..1, 0..1, 0..4), new(2, 4..5, 4..5, 4..8)], new SourceError("t.c", 2, 3, "x")).ShouldBe([2]);

    [Fact]
    public void A_missing_constant_no_line_names_can_be_any_value() => Blamed(new SourceError("a.c", 1, 1, "constant")).ShouldBe([4, 5]);

    [Fact]
    public void A_value_in_a_file_that_is_gone_has_no_name()
    {
        File.WriteAllText(Path.Combine(_root, "use.c"), "case LIMIT:");
        var output = new TreeOutput([Mutant(1, once: true)], [], [], new Dictionary<string, IReadOnlyList<PlacedMutant>> { ["gone.c"] = [new(1, 0..0, 0..0, 0..0)] });

        TreeBuild.Blame([new SourceError("use.c", 1, 0, "constant")], output, _root).Keys.ShouldBe([1]);
    }
}
