using System.Text.Json;
using MutateNet.Cli;
using MutateNet.Core;

namespace MutateNet.CSharp.Tests;

public sealed class PerformanceOptionTests
{
    private static CliApp.RunOptions? Parse(string[] args, MutateConfig config, out string? error, int? defaultConcurrency = null) =>
        CliApp.ParseRunOptions(CommandLine.Parse(args), config, Path.GetTempPath(), out error, defaultConcurrency);

    [Fact]
    public void Test_stages_default_to_three_and_come_from_the_command_line_over_the_config()
    {
        Assert.Equal(TestStages.DefaultMaxStages, Parse([], new MutateConfig(), out _)!.Scheduler.MaxTestStages);
        var config = new MutateConfig { TestStages = 2 };
        Assert.Equal(2, Parse([], config, out _)!.Scheduler.MaxTestStages);
        Assert.Equal(1, Parse(["--test-stages", "1"], config, out _)!.Scheduler.MaxTestStages);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("few")]
    public void Bad_test_stages_are_usage_errors(string value)
    {
        Assert.Null(Parse(["--test-stages", value], new MutateConfig(), out string? error));
        Assert.Contains("--test-stages", error, StringComparison.Ordinal);
    }

    [Fact]
    public void Every_run_collects_timings()
    {
        Assert.NotNull(Parse([], new MutateConfig(), out _)!.Scheduler.Timings);
        Assert.True(CommandLine.Parse(["run", "--timings"]).Has("--timings"));
    }

    [Fact]
    public void The_config_keys_are_test_stages_and_timings()
    {
        MutateConfig config = JsonSerializer.Deserialize("""{ "testStages": 1, "timings": true }""", CliJsonContext.Default.MutateConfig)!;

        Assert.Equal((1, true), (config.TestStages, config.Timings));
    }

    [Fact]
    public void CSharp_uses_a_host_per_core_unless_told_otherwise()
    {
        int csharp = CliApp.DefaultConcurrency(csharp: true);
        Assert.Equal(Math.Clamp(Environment.ProcessorCount, 1, 16), csharp);
        Assert.Equal(Math.Max(1, Environment.ProcessorCount / 2), CliApp.DefaultConcurrency(csharp: false));
        Assert.Equal(csharp, Parse([], new MutateConfig(), out _, csharp)!.Scheduler.Concurrency);
        Assert.Equal(3, Parse([], new MutateConfig { Concurrency = 3 }, out _, csharp)!.Scheduler.Concurrency);
        Assert.Equal(1, Parse(["--concurrency", "1"], new MutateConfig { Concurrency = 3 }, out _, csharp)!.Scheduler.Concurrency);
    }

    [Fact]
    public void The_console_says_when_idle_cores_added_processes()
    {
        Assert.Equal(
            "  23% of the cores were busy: running 4 at once from here on (--concurrency fixes the number)",
            CliApp.AutoConcurrencyLine(new SchedulerProgress(5, 100, null) { Concurrency = 4, BusyCores = 0.23 }, 2));
        Assert.Null(CliApp.AutoConcurrencyLine(new SchedulerProgress(0, 100, null) { Concurrency = 2 }, 2));
        Assert.Equal(Math.Clamp(Environment.ProcessorCount * 2, 1, 24), CliApp.AutoMaxConcurrency());
    }

    [Fact]
    public void The_timings_breakdown_lists_the_phases_the_hosts_and_hints()
    {
        var timings = new RunTimings();
        timings.Add("build tests", TimeSpan.FromSeconds(2));
        timings.Add("host start", TimeSpan.FromMilliseconds(400));
        timings.Add("host start", TimeSpan.FromMilliseconds(500));
        timings.Add("coverage request", TimeSpan.FromMilliseconds(100));
        timings.Add("mutant survived", TimeSpan.FromSeconds(9));
        timings.Add("mutant killed", TimeSpan.FromSeconds(1));
        timings.Add("stages skipped", TimeSpan.FromSeconds(30), 12);
        timings.Add("reports", TimeSpan.FromMilliseconds(150));
        var build = new MutationBuildResult { ProjectName = "Bank.Application", ProjectPath = "Bank.Application.csproj", Language = "csharp", Mutants = [], Timings = new PhaseTimings() };
        build.Timings.Add("emit", TimeSpan.FromSeconds(3));
        var testing = new SchedulerResult(368, TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(60), 100) { RunOverhead = TimeSpan.FromMilliseconds(30) };

        string text = TimingsReport.Format([build], testing, timings, 4, TimeSpan.FromSeconds(80));

        Assert.Contains("build tests", text, StringComparison.Ordinal);
        Assert.Contains("emit", text, StringComparison.Ordinal);
        Assert.Contains("368 tests, 1 requests, 30 ms fixed cost per request", text, StringComparison.Ordinal);
        Assert.Contains("100 tested on 4 host(s), 2400 ms per mutant per host", text, StringComparison.Ordinal);
        Assert.Contains("host start", text, StringComparison.Ordinal);
        Assert.Contains("hint: survivors took 90% of the mutant time", text, StringComparison.Ordinal);
        Assert.Contains("hint: test stages: 12 slower stages", text, StringComparison.Ordinal);
        Assert.DoesNotContain("hint: timeouts", text, StringComparison.Ordinal);
    }
}
