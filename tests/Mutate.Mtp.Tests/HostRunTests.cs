using System.Diagnostics;
using Microsoft.Testing.Platform.ServerMode.Client;

namespace MutateNet.Mtp.Tests;

public sealed class HostRunTests
{
    private static MtpTestNodeUpdateEventArgs Update(Guid runId, string test, string state) =>
        new(runId, [new MtpTestNodeUpdate(new Dictionary<string, object?> { ["uid"] = test, ["node-type"] = "action", ["execution-state"] = state }, null)]);

    [Fact]
    public void A_failure_of_the_run_itself_counts()
    {
        var run = new HostRun(["a"], Stopwatch.StartNew());

        run.Add(Update(run.Id, "a", "failed"));

        Assert.True(run.Failed.IsCompleted);
        Assert.Equal(TestOutcome.Failed, Assert.Single(run.Results).Outcome);
    }

    [Fact]
    public void A_failure_of_the_same_test_in_another_run_is_ignored()
    {
        var run = new HostRun(["a"], Stopwatch.StartNew());

        run.Add(Update(Guid.NewGuid(), "a", "failed"));

        Assert.False(run.Failed.IsCompleted);
        Assert.Empty(run.Results);
        Assert.Equal(TimeSpan.Zero, run.LastResult);
    }

    [Fact]
    public void A_test_that_was_not_requested_is_ignored()
    {
        var run = new HostRun(["a"], Stopwatch.StartNew());

        run.Add(Update(run.Id, "b", "failed"));

        Assert.False(run.Failed.IsCompleted);
        Assert.Empty(run.Results);
    }

    [Fact]
    public void Several_results_of_one_test_add_up_and_one_failure_fails_it()
    {
        var run = new HostRun(["a"], Stopwatch.StartNew());

        run.Add(new TestResult("a", TestOutcome.Passed, TimeSpan.FromMilliseconds(1), null));
        run.Add(new TestResult("a", TestOutcome.Failed, TimeSpan.FromMilliseconds(2), "no"));
        run.Add(new TestResult("a", TestOutcome.Passed, TimeSpan.FromMilliseconds(3), null));

        TestResult result = Assert.Single(run.Results);
        Assert.Equal(TestOutcome.Failed, result.Outcome);
        Assert.Equal("no", result.Message);
        Assert.Equal(TimeSpan.FromMilliseconds(6), result.Duration);
        Assert.True(run.Failed.IsCompleted);
    }

    [Fact]
    public void A_row_that_passes_after_a_row_that_failed_does_not_hide_the_failure()
    {
        var run = new HostRun(["a"], Stopwatch.StartNew());

        run.Add(Update(run.Id, "a", "passed"));
        run.Add(Update(run.Id, "a", "failed"));
        run.Add(Update(run.Id, "a", "passed"));

        Assert.True(run.Failed.IsCompleted);
        Assert.Equal(TestOutcome.Failed, Assert.Single(run.Results).Outcome);
    }
}
