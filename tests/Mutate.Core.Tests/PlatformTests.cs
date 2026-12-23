namespace MutateNet.Core.Tests;

public sealed class PlatformTests
{
    [Fact]
    public void Programs_end_in_exe_on_windows_only()
    {
        Assert.Equal("go.exe", Platform.Executable("go", windows: true));
        Assert.Equal("go", Platform.Executable("go", windows: false));
    }

    [Fact]
    public void Paths_ignore_case_on_windows_only()
    {
        Assert.Equal(StringComparison.OrdinalIgnoreCase, Platform.PathComparison(windows: true));
        Assert.Equal(StringComparison.Ordinal, Platform.PathComparison(windows: false));
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 1)]
    [InlineData(8, 4)]
    public void Half_the_cores_is_at_least_one(int cores, int expected) => Assert.Equal(expected, Platform.HalfTheCores(cores));
}
