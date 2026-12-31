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
    public void The_tests_without_a_result_are_missing()
    {
        var run = new HostRun(["a", "b", "c"], Stopwatch.StartNew());

        run.Add(Update(run.Id, "b", "passed"));

        run.Missing(["a", "b", "c"]).ShouldBe(["a", "c"]);
        run.Missing(["b"]).ShouldBeEmpty();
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

    [Fact]
    public void The_last_state_of_a_test_counts()
    {
        var run = new HostRun(["a"], Stopwatch.StartNew());

        run.Add(Update(run.Id, "a", "passed"));
        run.Add(Update(run.Id, "a", "skipped"));

        Assert.Equal(TestOutcome.Skipped, Assert.Single(run.Results).Outcome);
    }

    [Fact]
    public async Task Results_that_arrive_at_the_same_time_add_up()
    {
        var run = new HostRun(["a"], Stopwatch.StartNew());
        using var together = new Barrier(4);

        await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Factory.StartNew(() =>
        {
            for (int i = 0; i < 25; i++)
            {
                together.SignalAndWait(TestContext.Current.CancellationToken);
                run.Add(new TestResult("a", TestOutcome.Passed, TimeSpan.FromSeconds(1), null));
            }
        }, TestContext.Current.CancellationToken, TaskCreationOptions.LongRunning, TaskScheduler.Default)));

        Assert.Equal(TimeSpan.FromSeconds(100), Assert.Single(run.Results).Duration);
    }

    private static MtpTestNodeUpdateEventArgs Node(Guid runId, params (string Key, object? Value)[] properties) =>
        new(runId, [new MtpTestNodeUpdate(properties.ToDictionary(p => p.Key, p => p.Value), null)]);

    [Theory]
    [InlineData("passed", null, TestOutcome.Passed)]
    [InlineData("failed", "no", TestOutcome.Failed)]
    [InlineData("error", "no", TestOutcome.Failed)]
    [InlineData("timed-out", "no", TestOutcome.Failed)]
    [InlineData("skipped", "later", TestOutcome.Skipped)]
    // TUnit, when a test this one depends on failed.
    [InlineData("skipped", "Skipped due to failed dependencies", TestOutcome.Failed)]
    [InlineData("cancelled", null, TestOutcome.Cancelled)]
    [InlineData("in-progress", null, null)]
    [InlineData("discovered", null, null)]
    [InlineData(null, null, null)]
    public void Each_final_state_has_its_outcome(string? state, string? message, TestOutcome? outcome)
    {
        var run = new HostRun(["a"], Stopwatch.StartNew());

        run.Add(Node(run.Id, ("uid", "a"), ("node-type", "action"), ("execution-state", state), ("error.message", message), ("time.duration-ms", 1.5)));

        Assert.Equal(outcome is { } known ? [new TestResult("a", known, TimeSpan.FromMilliseconds(1.5), message)] : [], run.Results);
        Assert.Equal(outcome is not null, run.LastResult > TimeSpan.Zero);
        Assert.Equal(outcome == TestOutcome.Failed, run.Failed.IsCompleted);
    }

    [Fact]
    public void What_is_no_test_is_passed_over_and_the_rest_of_the_update_counts()
    {
        var run = new HostRun(["a", "b", "c"], Stopwatch.StartNew());
        MtpTestNodeUpdate[] changes =
        [
            .. Node(run.Id, ("node-type", "action"), ("execution-state", "passed")).Changes,
            .. Node(run.Id, ("uid", "a"), ("node-type", "group"), ("execution-state", "passed")).Changes,
            .. Node(run.Id, ("uid", "x"), ("node-type", "action"), ("execution-state", "passed")).Changes,
            .. Node(run.Id, ("uid", "b"), ("node-type", "action"), ("execution-state", "in-progress")).Changes,
            .. Node(run.Id, ("uid", "c"), ("node-type", "action"), ("execution-state", "passed")).Changes,
        ];

        run.Add(new MtpTestNodeUpdateEventArgs(run.Id, changes));

        Assert.Equal([new TestResult("c", TestOutcome.Passed, TimeSpan.Zero, null)], run.Results);
    }

    [Fact]
    public void Single_results_count_only_for_requested_tests()
    {
        var run = new HostRun(["a"], Stopwatch.StartNew());

        run.Add(new TestResult("b", TestOutcome.Failed, TimeSpan.Zero, null));
        Assert.Empty(run.Results);
        Assert.Equal(TimeSpan.Zero, run.LastResult);
        Assert.False(run.Failed.IsCompleted);

        run.Add(new TestResult("a", TestOutcome.Passed, TimeSpan.Zero, "first"));
        run.Add(new TestResult("a", TestOutcome.Skipped, TimeSpan.Zero, "second"));
        Assert.Equal([new TestResult("a", TestOutcome.Skipped, TimeSpan.Zero, "second")], run.Results);
        Assert.True(run.LastResult > TimeSpan.Zero);
        Assert.False(run.Failed.IsCompleted);
    }
}
