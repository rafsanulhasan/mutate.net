using MutateNet.Testing;

namespace MutateNet.Go.Tests;

/// <summary>Which mutant a compiler error is about.</summary>
public sealed class BlameTests : IDisposable
{
    // Offsets: line 1 is 0-3, line 2 is 4-7, line 3 is 8-11.
    private const string Text = "abc\ndef\nghi\n";
    private readonly string _root = Directory.CreateTempSubdirectory("mutate-go-blame-").FullName;

    public BlameTests()
    {
        File.WriteAllText(Path.Combine(_root, "a.go"), Text);
        File.WriteAllText(Path.Combine(_root, "b.go"), Text);
    }

    public void Dispose() => TestFolder.Delete(_root);

    private Dictionary<int, string> Blame(CompilerError error, params (int Id, int Start, int End)[] ranges) => Blame([error], ("a.go", ranges));

    private Dictionary<int, string> Blame(CompilerError[] errors, params (string File, (int Id, int Start, int End)[] Ranges)[] placed) =>
        GoLanguageModule.Blame(errors, placed.ToDictionary(p => p.File, p => p.Ranges.ToList()), _root);

    [Theory]
    [InlineData(2, 1, 4, 5)] // starts at the error
    [InlineData(2, 3, 6, 7)] // ends right after it
    [InlineData(1, 1, 0, 1)] // the first line
    [InlineData(3, 3, 10, 11)] // the last line
    public void An_error_belongs_to_the_mutant_it_points_into(int line, int column, int start, int end)
    {
        Dictionary<int, string> blamed = Blame(new CompilerError("a.go", line, column, "bad"), (7, start, end));

        Assert.Equal($"a.go:{line}:{column}: bad", Assert.Single(blamed, b => b.Key == 7).Value);
    }

    [Theory]
    [InlineData(2, 1, 5, 8)] // starts after the error
    [InlineData(2, 3, 4, 6)] // ends at the error
    [InlineData(0, 1, 0, 100)] // no such line
    [InlineData(5, 1, 0, 100)] // past the last line
    public void An_error_outside_a_mutant_blames_nothing(int line, int column, int start, int end) =>
        Assert.Empty(Blame(new CompilerError("a.go", line, column, "bad"), (7, start, end)));

    [Fact]
    public void An_error_on_the_empty_last_line_is_still_in_the_file() =>
        Assert.Equal([7], Blame(new CompilerError("a.go", 4, 1, "bad"), (7, 0, 100)).Keys);

    [Fact]
    public void The_smallest_mutant_around_an_error_is_blamed() =>
        Assert.Equal([2], Blame(new CompilerError("a.go", 3, 1, "bad"), (1, 0, 12), (2, 8, 11), (3, 2, 10)).Keys);

    [Fact]
    public void Every_error_is_looked_up_in_its_own_file()
    {
        Dictionary<int, string> blamed = Blame(
            [new CompilerError("b.go", 9, 1, "no such line"), new CompilerError("b.go", 1, 1, "first"), new CompilerError("b.go", 1, 2, "second"), new CompilerError("sub/../a.go", 2, 1, "third")],
            ("a.go", [(1, 4, 8), (3, 0, 4)]),
            ("b.go", [(2, 0, 4), (4, 4, 8)]));

        Assert.Equal([(1, "sub/../a.go:2:1: third"), (2, "b.go:1:1: first")], blamed.OrderBy(b => b.Key).Select(b => (b.Key, b.Value)));
    }

    [Fact]
    public void A_file_that_is_gone_has_one_empty_line() =>
        Assert.Equal([7], Blame([new CompilerError("gone.go", 1, 1, "x"), new CompilerError("gone.go", 2, 1, "y")], ("gone.go", [(7, 0, 1)])).Keys);
}
