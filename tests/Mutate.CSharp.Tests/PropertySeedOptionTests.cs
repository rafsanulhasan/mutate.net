using System.Text.Json;
using MutateNet.Cli;
using MutateNet.Core;

namespace MutateNet.CSharp.Tests;

public sealed class PropertySeedOptionTests
{
    private static CliApp.RunOptions? Parse(string[] args, MutateConfig config, out string? error) =>
        CliApp.ParseRunOptions(CommandLine.Parse(args), config, Path.GetTempPath(), out error);

    private static MutateConfig Config(string json) => JsonSerializer.Deserialize(json, CliJsonContext.Default.MutateConfig)!;

    [Fact]
    public void The_seed_is_0_unless_given_and_the_command_line_wins()
    {
        Assert.Equal(0, Parse([], new MutateConfig(), out _)!.PropertySeed);
        Assert.Equal(7, Parse([], Config("""{ "propertySeed": 7 }"""), out _)!.PropertySeed);
        Assert.Equal(9, Parse(["--property-seed", "9"], Config("""{ "propertySeed": 7 }"""), out _)!.PropertySeed);
    }

    [Fact]
    public void Random_leaves_the_inputs_random()
    {
        Assert.Null(Parse(["--property-seed", "random"], new MutateConfig(), out _)!.PropertySeed);
        Assert.Null(Parse([], Config("""{ "propertySeed": "random" }"""), out _)!.PropertySeed);
    }

    [Fact]
    public void Anything_else_is_a_usage_error()
    {
        Assert.Null(Parse(["--property-seed", "often"], new MutateConfig(), out string? error));
        Assert.Contains("--property-seed", error, StringComparison.Ordinal);
    }

    [Fact]
    public void Tests_with_threads_of_their_own_get_30_seconds_unless_a_limit_is_given()
    {
        Assert.Equal(TimeSpan.FromSeconds(5), Parse([], new MutateConfig(), out _)!.TimeoutBase(threadedTests: false));
        Assert.Equal(TimeSpan.FromSeconds(30), Parse([], new MutateConfig(), out _)!.TimeoutBase(threadedTests: true));
        Assert.Equal(TimeSpan.FromSeconds(2), Parse(["--timeout-ms", "2000"], new MutateConfig(), out _)!.TimeoutBase(threadedTests: true));
        Assert.Equal(TimeSpan.FromSeconds(5), Parse([], new MutateConfig { TimeoutMs = 5000 }, out _)!.TimeoutBase(threadedTests: true));
    }
}
