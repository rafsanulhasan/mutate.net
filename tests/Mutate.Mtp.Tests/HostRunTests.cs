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
}
