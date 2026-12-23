namespace MutateNet.Rust.Tests;

/// <summary>Which mutant a compiler error is about.</summary>
public sealed class BlameTests
{
    private static readonly string s_workspace = Path.Combine(Path.GetTempPath(), "ws");

    private static Dictionary<int, string> Blame(CompilerError[] errors, params (string File, (int Id, int Start, int End)[] Ranges)[] placed) =>
        RustLanguageModule.Blame(errors, placed.ToDictionary(p => p.File, p => p.Ranges.ToList()), Path.Combine(s_workspace, "pkg"), s_workspace);

    private static CompilerError Error(string message, params (int Start, int End)[] spans) =>
        new(message, [.. spans.Select(s => (Path.Combine("pkg", "src", "lib.rs"), s.Start, s.End))]);

    [Theory]
    [InlineData(10, 20, 10, 20)] // the same range
    [InlineData(10, 15, 10, 20)] // starts at the mutant's start
    [InlineData(15, 20, 10, 20)] // ends at its end
    [InlineData(10, 20, 10, 15)] // around it, from its start
    [InlineData(10, 20, 15, 20)] // around it, to its end
    public void An_error_in_or_around_a_mutant_blames_it(int errorStart, int errorEnd, int start, int end) =>
        Assert.Equal([7], Blame([Error("bad", (errorStart, errorEnd))], ("src/lib.rs", [(7, start, end)])).Keys);

    [Theory]
    [InlineData(9, 15)] // starts before the mutant
    [InlineData(15, 21)] // ends after it
    [InlineData(1, 2)]
    [InlineData(30, 31)]
    public void An_error_beside_a_mutant_blames_nothing(int start, int end) =>
        Assert.Empty(Blame([Error("bad", (start, end))], ("src/lib.rs", [(7, 10, 20)])));

    [Fact]
    public void The_smallest_mutant_around_an_error_is_blamed() =>
        Assert.Equal([2], Blame([Error("bad", (12, 13))], ("src/lib.rs", [(1, 0, 100), (2, 10, 15), (3, 5, 18)])).Keys);

    [Fact]
    public void An_error_over_a_whole_site_blames_all_its_mutants() =>
        Assert.Equal([1, 2], Blame([Error("bad", (0, 50))], ("src/lib.rs", [(1, 10, 20), (2, 20, 30), (3, 40, 60)])).Keys.Order());

    [Fact]
    public void Only_the_file_an_error_is_in_counts_and_every_place_does()
    {
        var elsewhere = new CompilerError("elsewhere", [(Path.Combine("pkg", "src", "a.rs"), 1, 2), (Path.Combine("other", "src", "lib.rs"), 25, 26)]);

        Dictionary<int, string> blamed = Blame(
            [Error("first\r\nmore", (1, 2), (11, 12)), Error("second", (11, 12)), elsewhere],
            ("src/lib.rs", [(1, 0, 5), (2, 10, 15), (3, 20, 30)]),
            ("src/a.rs", [(4, 0, 5)]));

        Assert.Equal([(1, "first"), (2, "first"), (4, "elsewhere")], blamed.OrderBy(b => b.Key).Select(b => (b.Key, b.Value)));
    }
}
