namespace MutateNet.Core;

/// <summary>Mutators whose mutants can leave tasks running after the test that started them has ended.</summary>
public static class LeftoverTasks
{
    /// <summary><c>Task.WhenAll</c> → <c>Task.WhenAny</c>, in C# and F#.</summary>
    public const string WhenAllToWhenAny = "async.whenall-to-whenany";

    /// <summary>
    /// True when the mutant needs a test host of its own: in a warm one, the tasks it left would go on while the next
    /// mutants are tested, and could change their verdicts.
    /// </summary>
    public static bool Leaves(string mutatorId) => mutatorId == WhenAllToWhenAny;
}
