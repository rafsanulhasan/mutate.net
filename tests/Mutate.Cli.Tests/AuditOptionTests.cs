using MutateNet.Core;

namespace MutateNet.Cli.Tests;

public sealed class AuditOptionTests
{
    private static CliApp.RunOptions? Parse(string[] args, MutateConfig config, out string? error) =>
        CliApp.ParseRunOptions(CommandLine.Parse(args), config, Path.GetTempPath(), out error);

    [Fact]
    public void The_command_line_wins_over_the_settings_and_it_is_off_by_default()
    {
        Assert.Multiple(
            () => Parse([], new MutateConfig(), out _)!.Scheduler.AuditPercent.ShouldBe(0),
            () => Parse(["--audit", "12.5"], new MutateConfig { Audit = 5 }, out _)!.Scheduler.AuditPercent.ShouldBe(12.5),
            () => Parse([], new MutateConfig { Audit = 5 }, out _)!.Scheduler.AuditPercent.ShouldBe(5));
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("101")]
    [InlineData("NaN")]
    [InlineData("some")]
    public void Anything_but_a_percentage_is_a_usage_error(string value)
    {
        Parse(["--audit", value], new MutateConfig(), out string? error).ShouldBeNull();
        error.ShouldBe("--audit (\"audit\") must be a percentage above 0, up to 100.");
    }

    [Fact]
    public void The_summary_lists_what_differs()
    {
        var result = new SchedulerResult(1, default, default, 1);
        var audit = new AuditReport(100, [.. Enumerable.Range(1, 22).Select(i => new AuditedMutant(i, "Account.cs", i, "rel.lt-to-le", MutantStatus.Killed, false, MutantStatus.Survived, AuditOutcome.Differs, null))]);

        string lines = CliApp.AuditLines(result with { Audit = audit });

        Assert.Multiple(
            () => CliApp.AuditLines(result).ShouldBeEmpty(),
            () => lines.ShouldStartWith("Audit     22 mutants tested again"),
            () => lines.ShouldContain("  Account.cs:20  "),
            () => lines.ShouldNotContain("  Account.cs:21  "),
            () => lines.ShouldContain("  and 2 more, in the report"));
    }
}
