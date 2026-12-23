using System.Text.Json;
using MutateNet.Cli;
using MutateNet.Core;

namespace MutateNet.CSharp.Tests;

public sealed class LoopDetectionOptionTests
{
    private static CliApp.RunOptions? Parse(string[] args, string config, out string? error) =>
        CliApp.ParseRunOptions(CommandLine.Parse(args), JsonSerializer.Deserialize(config, CliJsonContext.Default.MutateConfig)!, Path.GetTempPath(), out error);

    [Theory]
    [InlineData("{}", null, LoopDetection.Both)]
    [InlineData("""{ "loopDetection": "hit-limit" }""", null, LoopDetection.HitLimit)]
    [InlineData("""{ "loopDetection": "hit-limit" }""", "timeout", LoopDetection.Timeout)]
    [InlineData("""{ "loopDetection": "timeout", "hitLimitFactor": 50 }""", null, LoopDetection.Timeout)]
    [InlineData("""{ "timeoutMs": 5000 }""", "hit-limit", LoopDetection.HitLimit)]
    public void It_is_both_unless_given_and_the_command_line_wins(string config, string? option, LoopDetection expected) =>
        Assert.Equal(expected, Parse(option is null ? [] : ["--loop-detection", option], config, out _)!.Scheduler.LoopDetection);

    [Theory]
    [InlineData("{}", "sometimes", null, "both, hit-limit or timeout")]
    [InlineData("{}", "timeout", "50", "no effect")]
    [InlineData("{}", "hit-limit", "0", "above 0")]
    [InlineData("""{ "hitLimitFactor": 0 }""", "hit-limit", null, "above 0")]
    public void Choices_that_contradict_each_other_are_usage_errors(string config, string option, string? factor, string message)
    {
        Assert.Null(Parse(factor is null ? ["--loop-detection", option] : ["--loop-detection", option, "--hit-limit-factor", factor], config, out string? error));
        Assert.Contains(message, error, StringComparison.Ordinal);
    }
}
