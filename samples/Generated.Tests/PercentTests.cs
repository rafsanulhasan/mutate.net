using Generated;

namespace Generated.Tests;

public class PercentTests
{
    [Fact]
    public void Half_halves() => Assert.Equal(21, Percent.Half(42));

    // Generated code, tested at its edges: its IL mutants are killed.
    [Fact]
    public void Contains_includes_both_ends()
    {
        Assert.True(Percent.Contains(0));
        Assert.True(Percent.Contains(100));
        Assert.False(Percent.Contains(-1));
        Assert.False(Percent.Contains(101));
    }

    // Away from the edges only: the boundary mutants of Clamp survive.
    [Fact]
    public void Clamp_clamps()
    {
        Assert.Equal(0, Percent.Clamp(-50));
        Assert.Equal(100, Percent.Clamp(150));
        Assert.Equal(50, Percent.Clamp(50));
    }

    [Fact]
    public void Describe_describes()
    {
        Assert.Equal("outside", Percent.Describe(200));
        Assert.Equal("inside", Percent.Describe(50));
    }

    // Width has no test: its mutants have no coverage.

    [Fact]
    public void Lower_words_match() => Assert.True(Words.IsLowerWord("abc"));

    [Fact]
    public void Other_words_do_not_match() => Assert.False(Words.IsLowerWord("Abc1"));
}
