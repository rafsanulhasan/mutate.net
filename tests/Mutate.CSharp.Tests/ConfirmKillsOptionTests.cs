using System.Text.Json;
using MutateNet.Cli;
using MutateNet.Core;

namespace MutateNet.CSharp.Tests;

public sealed class ConfirmKillsOptionTests
{
    private static CliApp.RunOptions? Parse(string[] args, MutateConfig config, out string? error) =>
        CliApp.ParseRunOptions(CommandLine.Parse(args), config, Path.GetTempPath(), out error);

    [Fact]
    public void Kill_confirmation_is_off_by_default()
    {
        Assert.Equal(0, Parse([], new MutateConfig(), out _)!.Scheduler.ConfirmKills);
    }

    [Fact]
    public void The_flag_or_the_config_turns_it_on_with_two_runs_unless_told_otherwise()
    {
        Assert.Equal(CliApp.DefaultConfirmRuns, Parse(["--confirm-kills"], new MutateConfig(), out _)!.Scheduler.ConfirmKills);
        Assert.Equal(CliApp.DefaultConfirmRuns, Parse([], new MutateConfig { ConfirmKills = true }, out _)!.Scheduler.ConfirmKills);
        Assert.Equal(5, Parse(["--confirm-kills", "--confirm-runs", "5"], new MutateConfig(), out _)!.Scheduler.ConfirmKills);
        Assert.Equal(3, Parse([], new MutateConfig { ConfirmKills = true, ConfirmRuns = 3 }, out _)!.Scheduler.ConfirmKills);
        Assert.Equal(0, Parse([], new MutateConfig { ConfirmRuns = 3 }, out _)!.Scheduler.ConfirmKills);
    }

    [Fact]
    public void Confirm_runs_below_one_is_a_usage_error()
    {
        Assert.Null(Parse(["--confirm-kills", "--confirm-runs", "0"], new MutateConfig(), out string? error));
        Assert.Contains("--confirm-runs", error, StringComparison.Ordinal);
    }

    [Fact]
    public void The_config_keys_are_confirm_kills_and_confirm_runs()
    {
        MutateConfig config = JsonSerializer.Deserialize("""{ "confirmKills": true, "confirmRuns": 4 }""", CliJsonContext.Default.MutateConfig)!;

        Assert.Equal((true, 4), (config.ConfirmKills, config.ConfirmRuns));
    }

    [Fact]
    public void The_summary_line_names_the_flaky_tests()
    {
        var clean = new SchedulerResult(3, TimeSpan.Zero, TimeSpan.Zero, 3) { ConfirmedKills = 3 };
        var flaky = new SchedulerResult(3, TimeSpan.Zero, TimeSpan.Zero, 3) { ConfirmedKills = 1, FlakyTests = ["Orders.Slow"], RetestedKills = 2, UnconfirmedKills = 1 };

        Assert.Null(CliApp.ConfirmLine(new SchedulerResult(3, TimeSpan.Zero, TimeSpan.Zero, 3)));
        Assert.Contains("no killing test failed", CliApp.ConfirmLine(clean), StringComparison.Ordinal);
        Assert.Contains("Orders.Slow", CliApp.ConfirmLine(flaky), StringComparison.Ordinal);
        Assert.Contains("1 now survive", CliApp.ConfirmLine(flaky), StringComparison.Ordinal);
    }
}
