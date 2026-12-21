namespace MutateNet.Core;

/// <summary>
/// Whether a run tested everything it set out to test. Any part of the run (the scheduler when a time or mutant
/// budget runs out, the CLI when the run is cancelled) can mark it incomplete with a reason; the CLI then exits with
/// its "incomplete" code instead of judging a partial score. Thread-safe.
/// </summary>
public sealed class RunCompletion
{
    private readonly Lock _lock = new();
    private readonly List<string> _reasons = [];

    /// <summary>True until something marks the run incomplete.</summary>
    public bool IsComplete
    {
        get
        {
            lock (_lock)
            {
                return _reasons.Count == 0;
            }
        }
    }

    /// <summary>Why the run is incomplete, in the order the reasons were given; empty when it is complete.</summary>
    public IReadOnlyList<string> Reasons
    {
        get
        {
            lock (_lock)
            {
                return [.. _reasons];
            }
        }
    }

    /// <summary>Marks the run incomplete. A reason given twice is kept once.</summary>
    public void MarkIncomplete(string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        lock (_lock)
        {
            if (!_reasons.Contains(reason, StringComparer.Ordinal))
            {
                _reasons.Add(reason);
            }
        }
    }
}
