namespace MutateNet.Core;

/// <summary>Which limits stop a mutant that does not end: an endless loop, a deadlock, an await that never completes.</summary>
public enum LoopDetection
{
    /// <summary>The hit limit and the time limit; whichever is reached first stops the mutant.</summary>
    Both,

    /// <summary>The hit limit, with only a long time limit behind it (<see cref="SchedulerOptions.SafetyTimeLimit"/>).</summary>
    HitLimit,

    /// <summary>The time limit alone.</summary>
    Timeout,
}
