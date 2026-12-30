using System.Text;
using MutateNet.Testing;

namespace MutateNet.Python.Tests;

/// <summary>Which mutant a syntax error is about.</summary>
public sealed class BlameTests : IDisposable
{
    // Offsets: line 1 is 0-3, line 2 is 4-7, line 3 (without a line end) is 8-10.
    private const string Text = "abc\ndef\nghi";
    private readonly string _root = Directory.CreateTempSubdirectory("mutate-python-blame-").FullName;

    public BlameTests() => File.WriteAllText(Path.Combine(_root, "a.py"), Text);

    public void Dispose() => TestFolder.Delete(_root);

    private Dictionary<int, string> Blame(CompileError error, params (int Id, int Start, int End)[] ranges) => Blame([error], ("a.py", ranges));

    private Dictionary<int, string> Blame(CompileError[] errors, params (string File, (int Id, int Start, int End)[] Ranges)[] placed) =>
        PythonLanguageModule.Blame(errors, placed.ToDictionary(p => p.File, p => p.Ranges.ToList()), _root);

    [Theory]
    [InlineData(2, 1, 4, 5)] // starts at the error
    [InlineData(2, 3, 6, 7)] // ends right after it
    [InlineData(1, 1, 0, 1)] // the first line
    [InlineData(3, 3, 10, 11)] // the last line
    [InlineData(2, 0, 4, 5)] // a column before the line
    [InlineData(2, 99, 7, 8)] // a column past the line: its end
    public void An_error_belongs_to_the_mutant_it_points_into(int line, int column, int start, int end)
    {
        // The other mutant is on the same line as well, and smaller.
        Dictionary<int, string> blamed = Blame(new CompileError("a.py", line, column, "bad"), (7, start, end), (8, 5, 6));

        Assert.Equal((7, $"a.py:{line}:{column}: bad"), (Assert.Single(blamed).Key, blamed[7]));
    }

    [Theory]
    [InlineData(0, 5, true)] // reaches into the line
    [InlineData(6, 9, true)]
    [InlineData(0, 4, false)] // ends where the line starts
    [InlineData(7, 9, false)] // starts where it ends
    public void An_error_in_no_mutant_is_blamed_on_one_on_its_line(int start, int end, bool expected) =>
        Assert.Equal(expected ? [7] : [], Blame(new CompileError("a.py", 2, 2, "bad"), (7, start, end)).Keys);

    [Fact]
    public void The_smallest_mutant_around_an_error_is_blamed() =>
        Assert.Equal([2], Blame(new CompileError("a.py", 3, 1, "bad"), (1, 0, 11), (2, 8, 11), (3, 2, 10)).Keys);

    [Fact]
    public void A_mutant_that_ends_at_the_error_is_not_around_it() =>
        Assert.Equal([2], Blame(new CompileError("a.py", 2, 2, "bad"), (1, 4, 5), (2, 5, 9)).Keys);

    [Fact]
    public void An_error_past_the_last_line_blames_nothing() =>
        Assert.Empty(Blame(new CompileError("a.py", 4, 1, "bad"), (7, 0, 100)));

    [Fact]
    public void An_empty_first_line_has_no_mutants()
    {
        File.WriteAllText(Path.Combine(_root, "a.py"), "\nabc");

        Assert.Empty(Blame(new CompileError("a.py", 1, 3, "bad"), (7, 2, 4)));
        Assert.Equal([7], Blame(new CompileError("a.py", 2, 2, "bad"), (7, 2, 4)).Keys);
    }

    [Fact]
    public void Columns_count_characters_and_not_bytes()
    {
        // The emoji is one character for Python, four bytes in the file and two chars in .NET.
        const string Before = "é😀";
        File.WriteAllText(Path.Combine(_root, "a.py"), "x\n" + Before + "y");
        int at = 2 + Encoding.UTF8.GetByteCount(Before);

        Assert.Equal([2], Blame(new CompileError("a.py", 2, 3, "bad"), (1, 2, at), (2, at, at + 1)).Keys);
    }

    [Fact]
    public void Every_error_is_looked_up_in_its_own_file_and_the_first_one_counts()
    {
        Dictionary<int, string> blamed = Blame(
            [new CompileError("unknown.py", 1, 1, "x"), new CompileError("a.py", 9, 1, "no such line"), new CompileError("a.py", 1, 1, "first"), new CompileError("a.py", 1, 2, "second"), new CompileError("pkg\\gone.py", 1, 2, "gone")],
            ("a.py", [(1, 0, 4)]),
            ("pkg/gone.py", [(2, 0, 1), (3, 1, 4)]));

        Assert.Equal([(1, "a.py:1:1: first"), (2, "pkg\\gone.py:1:2: gone")], blamed.OrderBy(b => b.Key).Select(b => (b.Key, b.Value)));
    }
}
