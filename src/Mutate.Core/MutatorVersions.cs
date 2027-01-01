namespace MutateNet.Core;

/// <summary>
/// Mutators whose mutants behave differently than in an earlier version. Their mutants get other keys
/// (<see cref="MutantKey"/>), so a verdict that an earlier version stored is not reused for them.
/// </summary>
public static class MutatorVersions
{
    /// <summary>What stands for the mutator in a mutant's key: its id, with a number after a change of behaviour.</summary>
    public static string KeyOf(string mutatorId) => mutatorId switch
    {
        // Up to preview7 it failed every test that awaited the call.
        "async.configure-await-capture" => mutatorId + "#2",
        // Up to preview8 a thread that updated something else could close the window in which two threads meet.
        "property.parallel.check-then-act" or "property.parallel.interlocked-to-plain" => mutatorId + "#2",
        _ => mutatorId,
    };
}
