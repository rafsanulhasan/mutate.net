using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.Testing.Platform.ServerMode.Client;

namespace MutateNet.Mtp;

/// <summary>
/// One run request and the results that belong to it. Each run has its own, so a result can never count for the
/// mutant that is tested next: that mutant would be reported as killed by a failure it did not cause.
/// </summary>
/// <param name="testIds">The requested tests; results of others are ignored.</param>
/// <param name="watch">The run's clock.</param>
internal sealed class HostRun(IEnumerable<string> testIds, Stopwatch watch)
{
    // TUnit's reason for a test it left out because one it depends on ([DependsOn]) failed. That one runs along with it,
    // requested or not.
    private const string FailedDependency = "Skipped due to failed dependencies";

    private readonly HashSet<string> _requested = new(testIds, StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, TestResult> _results = new(StringComparer.Ordinal);
    private readonly TaskCompletionSource _failed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private long _lastResult;

    /// <summary>The id sent with the request; the host repeats it in every update.</summary>
    public Guid Id { get; } = Guid.NewGuid();

    /// <summary>Completes when a test fails.</summary>
    public Task Failed => _failed.Task;

    /// <summary>When the last result arrived, on the run's clock; zero before the first.</summary>
    public TimeSpan LastResult => TimeSpan.FromTicks(Interlocked.Read(ref _lastResult));

    /// <summary>The tests that reported a final state so far.</summary>
    public IReadOnlyList<TestResult> Results => [.. _results.Values];

    /// <summary>Takes the final states in an update, unless it belongs to another run.</summary>
    public void Add(MtpTestNodeUpdateEventArgs update)
    {
        if (update.RunId != Id)
        {
            return;
        }

        foreach (MtpTestNodeUpdate change in update.Changes)
        {
            if (change.Uid is not { } uid || change.NodeType != "action" || !_requested.Contains(uid))
            {
                continue;
            }

            TestOutcome? outcome = change.ExecutionState switch
            {
                "passed" => TestOutcome.Passed,
                "failed" or "error" or "timed-out" => TestOutcome.Failed,
                "skipped" when change.ErrorMessage == FailedDependency => TestOutcome.Failed,
                "skipped" => TestOutcome.Skipped,
                "cancelled" => TestOutcome.Cancelled,
                _ => null,
            };
            if (outcome is null)
            {
                continue;
            }

            TimeSpan duration = change.DurationInMilliseconds is { } ms ? TimeSpan.FromMilliseconds(ms) : TimeSpan.Zero;
            _results[uid] = new TestResult(uid, outcome.Value, duration, change.ErrorMessage);
            Interlocked.Exchange(ref _lastResult, watch.Elapsed.Ticks);
            if (outcome == TestOutcome.Failed)
            {
                _failed.TrySetResult();
            }
        }
    }

    /// <summary>
    /// Takes one result. A test case can report several (the rows of a theory that cannot be told apart): their times
    /// add up, and one failure fails it.
    /// </summary>
    public void Add(TestResult result)
    {
        if (!_requested.Contains(result.Id))
        {
            return;
        }

        _results.AddOrUpdate(result.Id, result, (_, earlier) =>
            (earlier.Outcome == TestOutcome.Failed ? earlier : result) with { Duration = earlier.Duration + result.Duration });
        Interlocked.Exchange(ref _lastResult, watch.Elapsed.Ticks);
        if (result.Outcome == TestOutcome.Failed)
        {
            _failed.TrySetResult();
        }
    }
}
