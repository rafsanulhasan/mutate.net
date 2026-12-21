using MutateNet.Cli;
using MutateNet.Core;

namespace MutateNet.CSharp.Tests;

public sealed class ThresholdsTests
{
    [Fact]
    public void Defaults_are_strykers()
    {
        MutationThresholds? thresholds = CliApp.ResolveThresholds(CommandLine.Parse([]), new MutateConfig(), out string? error);

        Assert.Null(error);
        Assert.Equal(new MutationThresholds(80, 60, 0), thresholds);
    }

    [Fact]
    public void The_command_line_wins_over_the_config()
    {
        var config = new MutateConfig { Thresholds = new ThresholdsConfig { High = 90, Low = 75, Break = 50 } };

        MutationThresholds? thresholds = CliApp.ResolveThresholds(CommandLine.Parse(["--break-at", "70", "--threshold-low=72.5"]), config, out _);

        Assert.Equal(new MutationThresholds(90, 72.5, 70), thresholds);
    }

    [Fact]
    public void Short_break_at_alias_is_accepted()
    {
        Assert.Equal(55, CliApp.ResolveThresholds(CommandLine.Parse(["-b", "55"]), new MutateConfig(), out _)?.Break);
    }

    [Theory]
    [InlineData("--threshold-low", "90")]
    [InlineData("--threshold-high", "50")]
    [InlineData("--threshold-low", "101")]
    [InlineData("--break-at", "lots")]
    public void Rejects_thresholds_out_of_range_or_order(string option, string value)
    {
        MutationThresholds? thresholds = CliApp.ResolveThresholds(CommandLine.Parse([option, value]), new MutateConfig(), out string? error);

        Assert.Null(thresholds);
        Assert.NotNull(error);
    }

    [Fact]
    public async Task Reads_thresholds_from_mutate_json()
    {
        string path = Path.Combine(Path.GetTempPath(), "mutate-thresholds-" + Guid.NewGuid().ToString("N") + ".json");
        File.WriteAllText(path, """{ "thresholds": { "high": 85, "low": 65, "break": 40 } }""");
        try
        {
            MutateConfig config = await MutateConfig.ReadAsync(path, TestContext.Current.CancellationToken);

            Assert.Equal(85, config.Thresholds?.High);
            Assert.Equal(65, config.Thresholds?.Low);
            Assert.Equal(40, config.Thresholds?.Break);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
