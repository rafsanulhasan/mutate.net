using MutateNet.Core;
using static MutateNet.Cli.Tests.Fakes;

namespace MutateNet.Cli.Tests;

public sealed class TimingsReportTests
{
    private static TimeSpan Ms(double milliseconds) => TimeSpan.FromMilliseconds(milliseconds);

    private static RunTimings Recorded(params (string Name, double Milliseconds, int Count)[] entries)
    {
        var timings = new RunTimings();
        foreach ((string name, double milliseconds, int count) in entries)
        {
            timings.Add(name, Ms(milliseconds), count);
        }

        return timings;
    }

    private static MutationBuildResult Built(string name) => new()
    {
        ProjectName = name,
        ProjectPath = name,
        Language = "csharp",
        Mutants = [],
        Timings = Timings(("load", 100), ("emit", 20)),
    };

    [Fact]
    public void Lists_the_phases_then_the_hosts_work()
    {
        RunTimings timings = Recorded(("build tests", 2000, 1), ("coverage request", 100, 3), ("reports", 150, 1));
        var testing = new SchedulerResult(368, Ms(1000), Ms(60000), 100) { RunOverhead = Ms(30), Concurrency = 8, HostCpuUtilization = 0.5 };

        Assert.Equal($"""
            Phase timings (wall clock):
              build tests                  2000 ms
              A:load                        100 ms
              A:emit                         20 ms
              B:load                        100 ms
              B:emit                         20 ms
              coverage pass                1000 ms   368 tests, 3 requests, 30 ms fixed cost per request
              mutants                     60000 ms   100 tested on 8 host(s) (the coverage pass kept 50% of {Environment.ProcessorCount} cores busy), 4800 ms per mutant per host
              reports                       150 ms
              total                       80000 ms
            Test hosts (summed over hosts running at once):
              coverage request           100 ms        3 x   mean    33 ms   max   100 ms

            """.ReplaceLineEndings("\n"), TimingsReport.Format([Built("A"), Built("B")], testing, timings, 4, Ms(80000)).ReplaceLineEndings("\n"));
    }

    [Fact]
    public void What_did_not_happen_is_left_out()
    {
        Assert.Equal("""
            Phase timings (wall clock):
              load                          100 ms
              emit                           20 ms
              total                         500 ms

            """.ReplaceLineEndings("\n"), TimingsReport.Format([Built("A")], null, new RunTimings(), 4, Ms(500)).ReplaceLineEndings("\n"));

        string text = TimingsReport.Format([], new SchedulerResult(1, Ms(1), Ms(5), 0), new RunTimings(), 4, Ms(500));
        Assert.Contains("1 tests, 0 requests, 0 ms fixed cost", text, StringComparison.Ordinal);
        Assert.Contains("   0 tested on 4 host(s), 0 ms per mutant per host", text, StringComparison.Ordinal);
    }

    private static string[] Hints(RunTimings timings, SchedulerResult? testing = null, double elapsed = 100_000) => [.. TimingsReport.Hints(testing, timings, Ms(elapsed))];

    [Fact]
    public void Survivors_are_a_hint_when_they_take_more_than_half()
    {
        Assert.Empty(Hints(Recorded(("mutant survived", 500, 5), ("mutant killed", 500, 5))));
        // "mutant run" is the sum of the others.
        Assert.Equal(
            ["survivors took 60% of the mutant time (120 ms each): a survivor runs every test that covers it, so slow tests that cover much of the code (integration, end-to-end) dominate. --test-filter or --mutate narrow the run; more --concurrency helps when the tests wait on I/O."],
            Hints(Recorded(("mutant run", 9000, 9), ("other", 9000, 9), ("mutant survived", 600, 5), ("mutant killed", 400, 5))));
        Assert.Empty(Hints(Recorded(("mutant survived", 0, 5))));
    }

    [Fact]
    public void Timeouts_are_a_hint_when_they_take_more_than_a_fifth()
    {
        Assert.Empty(Hints(Recorded(("mutant timeout", 200, 2), ("mutant killed", 800, 5))));
        Assert.Equal(
            ["timeouts took 25% of the mutant time (2 mutants, 100 ms each); with fast tests a lower --timeout-ms finds them sooner."],
            Hints(Recorded(("mutant timeout", 200, 2), ("mutant killed", 600, 5))));
    }

    [Fact]
    public void Fresh_hosts_are_a_hint_when_they_took_longer_than_the_others()
    {
        Assert.Empty(Hints(Recorded(("host start", 500, 2), ("host start (fresh)", 500, 5))));
        Assert.Empty(Hints(Recorded(("host start (fresh)", 500, 5))));
        Assert.Equal(
            ["5 mutants in static initializers each needed a fresh test host (120 ms to start) and every test."],
            Hints(Recorded(("host start", 500, 2), ("host start (fresh)", 600, 5))));
    }

    [Fact]
    public void Building_is_a_hint_when_it_took_more_than_a_quarter()
    {
        Assert.Empty(Hints(Recorded(("build tests", 250, 1)), elapsed: 1000));
        Assert.Equal(["building the test projects took 30% of the run."], Hints(Recorded(("build tests", 300, 1)), elapsed: 1000));
        Assert.Empty(Hints(Recorded(("build tests", 300, 1)), elapsed: 0));
    }

    [Theory]
    [InlineData(9999, "9999 ms")]
    [InlineData(10000, "10 s")]
    [InlineData(61500, "62 s")]
    public void Skipped_stages_are_a_hint_when_mutants_ran(double milliseconds, string duration)
    {
        RunTimings timings = Recorded(("stages skipped", milliseconds, 12));

        Assert.Equal(
            [$"test stages: 12 slower stages were left out because a faster test had killed the mutant (their tests take {duration} at baseline, summed; --test-stages 1 turns this off)."],
            Hints(timings, new SchedulerResult(1, default, default, 1)));
        Assert.Empty(Hints(timings, new SchedulerResult(1, default, default, 0)));
        Assert.Empty(Hints(timings));
    }

    [Fact]
    public void Hints_end_the_breakdown()
    {
        string text = TimingsReport.Format([], null, Recorded(("build tests", 300, 1)), 4, Ms(1000)).ReplaceLineEndings("\n");

        Assert.EndsWith("  total                        1000 ms\n  hint: building the test projects took 30% of the run.\n", text, StringComparison.Ordinal);
    }
}
