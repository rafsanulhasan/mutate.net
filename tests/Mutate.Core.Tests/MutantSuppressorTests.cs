namespace MutateNet.Core.Tests;

/// <summary>Which of the attributes, comments, .editorconfig levels and lines decides about a mutant, in any language.</summary>
public sealed class MutantSuppressorTests
{
    private static readonly string s_project = Path.GetFullPath("/repo/app/app.proj");

    private static Mutant New(int id, int line, string mutator = "arith.plus-to-minus", string file = "a.py", MutantStatus status = MutantStatus.Pending, string? reason = null) => new()
    {
        Id = id, Key = new MutantKey((UInt128)id), MutatorId = mutator, Description = "", FilePath = file, Location = new SourceLocation(line, 5, line, 8, 0, 3),
        OriginalText = "a+b", ReplacementText = "a-b", Status = status, StatusReason = reason,
    };

    private static MutationBuildResult Result(params Mutant[] mutants) => new()
    {
        ProjectName = "app", ProjectPath = s_project, Language = "python", Mutants = mutants, Timings = new PhaseTimings(),
        EquivalentMutants = [new EquivalentMutant("a.py", 3, "arith.x", "equivalent.x", "", "")],
    };

    private static string? Unknown(string name) => name is "arith.*" or "rel.*" or "arith.plus-to-minus" or "*" ? null : $"there is no mutator '{name}'.";

    private static (MutationBuildResult Result, IReadOnlyList<ExclusionProblem> Problems) Apply(MutationBuildResult result, string source, string editorConfig = "", MutationFilter? filter = null)
    {
        var suppressor = new MutantSuppressor(Unknown, new EditorConfigLevels(path => path == Path.GetFullPath("/repo/.editorconfig") ? editorConfig : null));
        MutationBuildResult applied = suppressor.Apply(result, filter ?? MutationFilter.All, file => file == "gone.py" ? null : source);
        return (applied, suppressor.Problems);
    }

    [Fact]
    public void The_line_beats_the_block_the_block_the_attribute_and_all_of_them_editorconfig()
    {
        MutationBuildResult result = Result([.. Enumerable.Range(1, 9).Select(i => New(i, i))]) with
        {
            Exclusions =
            [
                new MutantExclusion("a.py", 4, 1, 9, 1, [], "attribute", "a.py", 3) { Reason = "why" },
                new MutantExclusion(null, 0, 0, 0, 0, ["rel.*"], "project", "a.py", 1),
            ],
        };

        (MutationBuildResult applied, IReadOnlyList<ExclusionProblem> problems) = Apply(result, """
            x
            y # mutate-disable-line arith.*
            z
            in
            # #START MUTATE_ENABLE_LINES arith.*
            in
            # #END MUTATE_ENABLE_LINES
            in
            out
            """, "[*.py]\nmutate_mutator.default.severity = none");

        Assert.Multiple(
            () => problems.ShouldBeEmpty(),
            () => applied.ShouldBeSameAs(result),
            () => applied.Mutants.Where(m => !m.Suppressed).Select(m => m.Id).ShouldBe([6]),
            () => applied.Mutants.Where(m => m.Suppressed).ShouldAllBe(m => m.Status == MutantStatus.Ignored),
            () => applied.Mutants[1].StatusReason.ShouldBe("Left out by mutate-disable-line (a.py:2)."),
            () => applied.Mutants[3].StatusReason.ShouldBe("Left out by attribute (a.py:3): why"),
            () => applied.Mutants[8].StatusReason.ShouldBe("Left out by .editorconfig (../.editorconfig:2)."));
    }

    [Fact]
    public void Levels_other_than_none_are_the_survivors_severity()
    {
        MutationBuildResult applied = Apply(
            Result(New(1, 1), New(2, 1, "rel.lt-to-le"), New(3, 1, "bool.not"), New(4, 1, "string.x")),
            "a",
            "[*]\nmutate_mutator.arith.severity = error\nmutate_mutator.rel.severity = suggestion\nmutate_mutator.bool.severity = silent").Result;

        Assert.Multiple(
            () => applied.Mutants.Select(m => m.Severity).ShouldBe([SurvivorSeverity.Error, SurvivorSeverity.Suggestion, SurvivorSeverity.Silent, null]),
            () => applied.Mutants.ShouldAllBe(m => !m.Suppressed));
    }

    [Fact]
    public void What_an_engine_or_the_build_left_out_keeps_its_reason_unless_the_comment_is_ours()
    {
        MutationBuildResult applied = Apply(
            Result(
                New(1, 1, status: MutantStatus.Ignored, reason: "Disabled by a mutate-disable comment."),
                New(2, 1, status: MutantStatus.Ignored, reason: "It runs in no test."),
                New(3, 1, status: MutantStatus.CompileError, reason: "E1"),
                New(4, 1, file: "gone.py")),
            "a # mutate-disable-line").Result;

        Assert.Multiple(
            () => applied.Mutants.Select(m => m.StatusReason).ShouldBe(["Left out by mutate-disable-line (a.py:1).", "It runs in no test.", "Left out by mutate-disable-line (a.py:1).", null]),
            () => applied.Mutants[3].Status.ShouldBe(MutantStatus.Pending));
    }

    [Fact]
    public void Unknown_names_and_broken_blocks_are_errors_with_their_place_once_each()
    {
        IReadOnlyList<ExclusionProblem> problems = Apply(
            Result(New(1, 1), New(2, 2)) with { ExclusionProblems = [new ExclusionProblem("b.py", 7, "from the language.", IsError: false)] },
            "a # mutate-disable-line arit.*\n# #START MUTATE_DISABLE_LINES",
            "[*]\nmutate_mutator.arith.severity = error\nmutate_mutator.aritt.severity = error\nmutate_mutator.default.severity = eror").Problems;

        problems.Select(p => $"{Path.GetFileName(p.File)}:{p.Line} {p.IsError} {p.Message[..Math.Min(18, p.Message.Length)]}").ShouldBe(
            ["b.py:7 False from the language.", "a.py:2 True the #START MUTATE_", "a.py:1 True there is no mutato", ".editorconfig:4 True 'eror' is no level", ".editorconfig:3 True there is no mutato"],
            ignoreOrder: true);
    }

    [Fact]
    public void Mutants_outside_the_lines_asked_for_are_not_in_the_run()
    {
        var filter = new MutationFilter { IncludeFiles = ["a.py", "b.py"], IncludeLines = [new FileLines("a.py", 2, 3)], ExcludeLines = [new FileLines("*.py", 3, 3)] };

        (MutationBuildResult applied, IReadOnlyList<ExclusionProblem> problems) = Apply(
            Result(New(1, 1), New(2, 2), New(3, 3), New(4, 4), New(5, 1, file: "b.py"), New(6, 3, file: "b.py")), "1\n2\n3\n4\n", filter: filter);

        Assert.Multiple(
            () => problems.ShouldBeEmpty(),
            () => applied.Mutants.Select(m => m.Id).ShouldBe([2, 5]),
            () => applied.LastMutantId.ShouldBe(6),
            () => applied.EquivalentMutants.ShouldBeEmpty());
    }

    [Theory]
    [InlineData(5, 9, "--mutate: a.py:5-9: the file has only 4 lines.", true)]
    [InlineData(3, 3, "--mutate: a.py:3: no mutant starts in these lines.", false)]
    public void Lines_that_are_not_there_are_an_error_and_lines_without_mutants_a_warning(int first, int last, string message, bool isError)
    {
        var filter = new MutationFilter { IncludeFiles = ["a.py"], IncludeLines = [new FileLines("a.py", first, last)] };

        ExclusionProblem problem = Apply(Result(New(1, 1)), "1\n2\n3\n4\n", filter: filter).Problems.ShouldHaveSingleItem();

        Assert.Multiple(() => problem.ToString().ShouldBe(message), () => problem.IsError.ShouldBe(isError));
    }

    [Fact]
    public void No_earlier_verdict_is_kept_for_a_mutant_left_out()
    {
        Mutant[] mutants = [New(1, 1, status: MutantStatus.Killed), New(2, 2, status: MutantStatus.Killed)];
        var cache = ResultCache.Empty();
        TestCoverage[] tests = [new TestCoverage("t", "t", true, TimeSpan.Zero, [], "f")];
        foreach (Mutant mutant in mutants)
        {
            cache.Record(mutant, tests);
        }

        mutants[1].Suppress("why");

        ResultCache.Parse(cache.Write(mutants)).Count.ShouldBe(1);
    }
}
