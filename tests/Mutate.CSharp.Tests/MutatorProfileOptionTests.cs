using System.Text.Json;
using MutateNet.Cli;
using MutateNet.Core;

namespace MutateNet.CSharp.Tests;

public sealed class MutatorProfileOptionTests
{
    private static CliApp.RunOptions? Parse(string[] args, MutateConfig config, out string? error) =>
        CliApp.ParseRunOptions(CommandLine.Parse(args), config, Path.GetTempPath(), out error);

    [Fact]
    public void The_default_profile_and_no_includes_by_default()
    {
        CliApp.RunOptions options = Parse([], new MutateConfig(), out _)!;

        Assert.Equal(MutatorProfile.Default, options.Filter.Profile);
        Assert.Empty(options.Filter.IncludeMutators);
    }

    [Fact]
    public void The_profile_and_includes_come_from_the_command_line_over_the_config()
    {
        var config = new MutateConfig { MutatorProfile = "all", IncludeMutators = ["return.*"] };

        CliApp.RunOptions fromConfig = Parse([], config, out _)!;
        CliApp.RunOptions fromArgs = Parse(["--mutator-profile", "strong", "--include-mutator", "with.remove"], config, out _)!;

        Assert.Equal(MutatorProfile.All, fromConfig.Filter.Profile);
        Assert.Equal(["return.*"], fromConfig.Filter.IncludeMutators);
        Assert.Equal(MutatorProfile.Strong, fromArgs.Filter.Profile);
        Assert.Equal(["return.*", "with.remove"], fromArgs.Filter.IncludeMutators);
    }

    [Fact]
    public void An_unknown_profile_is_a_usage_error()
    {
        Assert.Null(Parse(["--mutator-profile", "extreme"], new MutateConfig(), out string? error));
        Assert.Contains("--mutator-profile", error, StringComparison.Ordinal);
    }

    [Fact]
    public void The_config_keys_are_mutator_profile_and_include_mutators()
    {
        MutateConfig config = JsonSerializer.Deserialize("""{ "mutatorProfile": "strong", "includeMutators": ["time.*"] }""", CliJsonContext.Default.MutateConfig)!;

        Assert.Equal("strong", config.MutatorProfile);
        Assert.Equal(["time.*"], config.IncludeMutators);
    }

    [Theory]
    [InlineData("Advanced", "strong")]
    [InlineData("Complete", "all")]
    [InlineData("Standard", null)]
    public void Stryker_mutation_levels_map_to_profiles(string level, string? profile)
    {
        using JsonDocument document = JsonDocument.Parse($$"""{ "stryker-config": { "mutation-level": "{{level}}" } }""");
        StrykerConfig.ImportResult result = StrykerConfig.Import(document.RootElement, Path.GetTempPath());

        Assert.Equal(profile, result.Config.MutatorProfile);
        Assert.DoesNotContain(result.Notes, n => n.Contains("mutation-level", StringComparison.Ordinal));
    }

    [Fact]
    public async Task List_mutators_shows_each_profile_and_filters_by_one()
    {
        var all = new StringWriter();
        var strong = new StringWriter();
        var defaults = new StringWriter();
        Assert.Equal(CliApp.Success, await CliApp.RunAsync(["list-mutators"], "dotnet-mutate", all, TextWriter.Null, TestContext.Current.CancellationToken));
        Assert.Equal(CliApp.Success, await CliApp.RunAsync(["list-mutators", "--mutator-profile", "strong"], "dotnet-mutate", strong, TextWriter.Null, TestContext.Current.CancellationToken));
        Assert.Equal(CliApp.Success, await CliApp.RunAsync(["list-mutators", "--mutator-profile", "default"], "dotnet-mutate", defaults, TextWriter.Null, TestContext.Current.CancellationToken));

        Assert.Matches(@"(?m)^constant\.increment\s+all\s", all.ToString());
        Assert.Matches(@"(?m)^return\.default\s+strong\s", strong.ToString());
        Assert.DoesNotMatch(@"(?m)^constant\.increment\s", strong.ToString());
        Assert.DoesNotMatch(@"(?m)^return\.default\s", defaults.ToString());
        Assert.Matches(@"(?m)^arith\.plus-to-minus\s+default\s", defaults.ToString());
    }
}
