using System.Text.Json;
using MutateNet.Cli;
using MutateNet.Core;

namespace MutateNet.CSharp.Tests;

public sealed class BudgetOptionTests
{
    private static CliApp.RunOptions? Parse(string[] args, MutateConfig config, out string? error) =>
        CliApp.ParseRunOptions(CommandLine.Parse(args), config, Path.GetTempPath(), out error);

    [Fact]
    public void No_budget_by_default()
    {
        CliApp.RunOptions options = Parse([], new MutateConfig(), out _)!;

        Assert.Null(options.Scheduler.MaxMutants);
        Assert.Null(options.Scheduler.TimeBudget);
    }

    [Fact]
    public void Budgets_come_from_the_command_line_over_the_config()
    {
        var config = new MutateConfig { MaxMutants = 50, TimeBudget = "10m" };

        CliApp.RunOptions fromConfig = Parse([], config, out _)!;
        CliApp.RunOptions fromArgs = Parse(["--max-mutants", "20", "--time-budget", "1h30m"], config, out _)!;

        Assert.Equal((50, TimeSpan.FromMinutes(10)), (fromConfig.Scheduler.MaxMutants, fromConfig.Scheduler.TimeBudget));
        Assert.Equal((20, TimeSpan.FromMinutes(90)), (fromArgs.Scheduler.MaxMutants, fromArgs.Scheduler.TimeBudget));
    }

    [Theory]
    [InlineData("--max-mutants", "0", "--max-mutants")]
    [InlineData("--max-mutants", "many", "--max-mutants")]
    [InlineData("--time-budget", "soon", "--time-budget")]
    [InlineData("--time-budget", "0s", "--time-budget")]
    public void Bad_budgets_are_usage_errors(string option, string value, string mentioned)
    {
        Assert.Null(Parse([option, value], new MutateConfig(), out string? error));
        Assert.Contains(mentioned, error, StringComparison.Ordinal);
    }

    [Fact]
    public void The_config_keys_are_max_mutants_and_time_budget()
    {
        MutateConfig config = JsonSerializer.Deserialize("""{ "maxMutants": 30, "timeBudget": "90s" }""", CliJsonContext.Default.MutateConfig)!;

        Assert.Equal((30, "90s"), (config.MaxMutants, config.TimeBudget));
    }

    [Fact]
    public void An_incomplete_run_gets_its_own_summary_line_and_exit_code()
    {
        var complete = new SchedulerResult(1, TimeSpan.Zero, TimeSpan.Zero, 3);
        var cut = new SchedulerResult(1, TimeSpan.Zero, TimeSpan.Zero, 3) { Untested = 2, IncompleteReason = "--max-mutants 3 left 2 untested (2 of 5 mutants that needed a test run)." };

        Assert.Equal(4, CliApp.Incomplete);
        Assert.Contains("--max-mutants 3", CliApp.IncompleteLine(cut), StringComparison.Ordinal);
        Assert.StartsWith("INCOMPLETE", CliApp.IncompleteLine(cut), StringComparison.Ordinal);
        Assert.Null(CliApp.IncompleteLine(complete));
    }
}
