namespace MutateNet.Mtp;

/// <summary>
/// Gives the threads of test hosts the stack that they have on most Linux systems. Every mutant in a method makes its frames larger, so code
/// that calls itself reaches the end of the stack sooner than without mutants. On Windows and macOS a thread has 1.5 MB, and one test of
/// Scriban, which nests 250 levels deep, failed there before the first mutant.
/// </summary>
internal static class HostStack
{
    /// <summary>The runtime's setting for the stack of threads that do not ask for a size, a hexadecimal number of bytes.</summary>
    internal const string Variable = "DOTNET_Thread_DefaultStackSize";

    /// <summary>8 MB. It is reserved, and only what a thread uses takes memory.</summary>
    internal const string Size = "0x800000";

    private const string OldVariable = "COMPlus_Thread_DefaultStackSize";

    /// <summary>Sets it for a host whose environment says nothing about it: <paramref name="read"/> gives what it would find there.</summary>
    public static void Enlarge(Func<string, string?> read, Action<string, string> set)
    {
        if (string.IsNullOrEmpty(read(Variable)) && string.IsNullOrEmpty(read(OldVariable)))
        {
            set(Variable, Size);
        }
    }
}
