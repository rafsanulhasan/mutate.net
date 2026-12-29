using MutateNet.Cli;
using MutateNet.Core;

namespace MutateNet.Cli.Tests;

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
    public void Summary_shows_shares_the_verdict_and_the_thresholds()
    {
        var score = new MutationScore(Killed: 5, Survived: 3, Timeout: 1, HitLimit: 2, NoCoverage: 2, CompileError: 0, RuntimeError: 0, Ignored: 0, Pending: 0, Unconfirmed: 0, ScoringRule: MutationScore.StopsCount);

        string lines = CliApp.ScoreLines(score, new MutationThresholds(70, 40, 30));

        Assert.Contains("Mutants   13: Killed 38.5% (5) · Timeout 7.7% (1) · Hit limit 15.4% (2) · Survived 23.1% (3) · No coverage 15.4% (2)", lines, StringComparison.Ordinal);
        Assert.Contains("Not counted as mutants: Compile error 0", lines, StringComparison.Ordinal);
        Assert.Contains("Score     61.5% ⚠ warning: between low 40% and high 70% (covered code: 72.7%)", lines, StringComparison.Ordinal);
        Assert.Contains("Threshold high 70% · low 40% · break 30%: passed", lines, StringComparison.Ordinal);
        Assert.Contains("❌ below break 65%", CliApp.ScoreLines(score, new MutationThresholds(70, 40, 65)), StringComparison.Ordinal);
        Assert.Contains(": failed", CliApp.ScoreLines(score with { Unconfirmed = 1 }, new MutationThresholds(70, 40, 65)), StringComparison.Ordinal);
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
