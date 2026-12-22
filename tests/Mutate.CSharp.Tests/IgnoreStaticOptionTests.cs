using MutateNet.Cli;

namespace MutateNet.CSharp.Tests;

public sealed class IgnoreStaticOptionTests
{
    [Theory]
    [InlineData(new string[0], null, false)]
    [InlineData(new[] { "--ignore-static" }, null, true)]
    [InlineData(new string[0], true, true)]
    [InlineData(new string[0], false, false)]
    [InlineData(new[] { "--ignore-static" }, false, true)]
    public void Ignore_static_comes_from_the_flag_or_the_config(string[] args, bool? configured, bool expected)
    {
        CliApp.RunOptions? options = CliApp.ParseRunOptions(CommandLine.Parse(["run", .. args]), new MutateConfig { IgnoreStatic = configured }, Path.GetTempPath(), out string? error);

        Assert.Null(error);
        Assert.Equal(expected, options!.Scheduler.IgnoreStatic);
    }

    [Fact]
    public async Task The_help_names_the_option()
    {
        using var output = new StringWriter();
        using var error = new StringWriter();

        await CliApp.RunAsync(["--help"], "dotnet mutate", output, error, TestContext.Current.CancellationToken);

        Assert.Contains("--ignore-static", output.ToString(), StringComparison.Ordinal);
    }
}
