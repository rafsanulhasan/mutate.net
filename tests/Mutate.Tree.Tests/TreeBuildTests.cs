using MutateNet.Core;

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
}
