using System.Text.Json;
using MutateNet.Cli;
using MutateNet.Core;
using MutateNet.CSharp;

namespace MutateNet.Cli.Tests;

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
    [InlineData("Basic")]
    [InlineData("standard")]
    [InlineData("Advanced")]
    [InlineData("COMPLETE")]
    public void Stryker_mutation_levels_are_imported_as_mutation_levels(string level)
    {
        using JsonDocument document = JsonDocument.Parse($$"""{ "stryker-config": { "mutation-level": "{{level}}" } }""");
        StrykerConfig.ImportResult result = StrykerConfig.Import(document.RootElement, Path.GetTempPath());

        Assert.Equal(MutationLevels.Parse(level).ToString(), result.Config.MutationLevel);
        Assert.Null(result.Config.MutatorProfile);
        Assert.DoesNotContain(result.Notes, n => n.Contains("mutation-level", StringComparison.Ordinal));
    }

    [Fact]
    public void An_unknown_Stryker_mutation_level_is_dropped_with_a_note()
    {
        using JsonDocument document = JsonDocument.Parse("""{ "stryker-config": { "mutation-level": "Extreme" } }""");
        StrykerConfig.ImportResult result = StrykerConfig.Import(document.RootElement, Path.GetTempPath());

        Assert.Null(result.Config.MutationLevel);
        Assert.Contains(result.Notes, n => n.Contains("mutation-level", StringComparison.Ordinal));
    }

    [Fact]
    public void The_mutation_level_comes_from_the_command_line_or_the_config()
    {
        Assert.Null(Parse([], new MutateConfig(), out _)!.Filter.Level);
        Assert.Equal(MutationLevel.Basic, Parse(["--mutation-level", "basic"], new MutateConfig(), out _)!.Filter.Level);
        Assert.Equal(MutationLevel.Advanced, Parse([], new MutateConfig { MutationLevel = "Advanced" }, out _)!.Filter.Level);

        // One on the command line wins over the other in the config.
        Assert.Equal(MutationLevel.Complete, Parse(["--mutation-level", "Complete"], new MutateConfig { MutatorProfile = "strong" }, out _)!.Filter.Level);
        Assert.Null(Parse(["--mutator-profile", "strong"], new MutateConfig { MutationLevel = "Basic" }, out _)!.Filter.Level);
    }

    [Fact]
    public void An_unknown_level_or_both_options_are_usage_errors()
    {
        Assert.Null(Parse(["--mutation-level", "Extreme"], new MutateConfig(), out string? error));
        Assert.Contains("--mutation-level", error, StringComparison.Ordinal);
        Assert.Null(Parse(["--mutation-level", "Basic", "--mutator-profile", "strong"], new MutateConfig(), out error));
        Assert.Contains("not both", error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("arith.plus-to-minus", MutationLevel.Basic)]
    [InlineData("pattern.lt-to-le", MutationLevel.Basic)]
    [InlineData("null.coalesce-left", MutationLevel.Basic)]
    [InlineData("bool.true-to-false", MutationLevel.Standard)]
    [InlineData("linq.first-to-last", MutationLevel.Standard)]
    [InlineData("string.to-empty", MutationLevel.Standard)]
    [InlineData("async.configure-await-capture", MutationLevel.Standard)]
    [InlineData("string.toupper-to-tolower", MutationLevel.Advanced)]
    [InlineData("initializer.collection-expression-to-empty", MutationLevel.Advanced)]
    [InlineData("return.default", MutationLevel.Advanced)]
    [InlineData("constant.increment", MutationLevel.Complete)]
    public void Each_mutator_has_the_level_Stryker_gives_its_kind(string id, MutationLevel level)
    {
        MutatorDescriptor descriptor = MutationEngine.Mutators.First(d => d.Id == id);

        Assert.Equal(level, MutationLevels.Of(descriptor));
    }

    [Fact]
    public void Each_level_runs_the_levels_before_it_and_more()
    {
        int[] counts = [.. Enum.GetValues<MutationLevel>().Select(l => MutationEngine.Mutators.Count(d => MutatorProfiles.IsEnabled(d, new MutationFilter { Level = l })))];

        Assert.True(counts[0] > 0);
        for (int i = 1; i < counts.Length; i++)
        {
            Assert.True(counts[i] > counts[i - 1], $"level {i} runs {counts[i]}, level {i - 1} {counts[i - 1]}");
        }

        // The rest wait for a kind of test, not for a level (see TestLibraryMutators).
        Assert.Equal(MutationEngine.Mutators.Count(d => !d.NeedsTestLibrary), counts[^1]);
    }

    [Fact]
    public async Task List_mutators_shows_the_level_and_filters_by_one()
    {
        var basic = new StringWriter();
        Assert.Equal(CliApp.Success, await CliApp.RunAsync(["list-mutators", "--mutation-level", "Basic"], "dotnet-mutate", basic, TextWriter.Null, TestContext.Current.CancellationToken));

        Assert.Matches(@"(?m)^arith\.plus-to-minus\s+default\s+Basic\s", basic.ToString());
        Assert.DoesNotMatch(@"(?m)^bool\.", basic.ToString());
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
