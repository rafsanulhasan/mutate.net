using System.Diagnostics;
using System.Runtime.InteropServices;

namespace MutateNet.Mtp;

/// <summary>
/// Gives the threads of test hosts the stack that they have on most Linux systems. Every mutant in a method makes its frames larger, so code
/// that calls itself reaches the end of the stack sooner than without mutants. On Windows and macOS a thread has 1.5 MB, and one test of
/// Scriban, which nests 250 levels deep, failed there before the first mutant.
/// </summary>
internal static partial class HostStack
{
    /// <summary>The runtime's setting for the stack of threads that do not ask for a size, a hexadecimal number of bytes.</summary>
    internal const string Variable = "DOTNET_Thread_DefaultStackSize";

    /// <summary>8 MB. It is reserved, and only what a thread uses takes memory.</summary>
    internal const string Size = "0x800000";

    private const string OldVariable = "COMPlus_Thread_DefaultStackSize";

    /// <summary>What Windows says of a process that ended because its stack was full (STATUS_STACK_OVERFLOW).</summary>
    private const int WindowsExitCode = unchecked((int)0xC00000FD);

    private static readonly TimeSpan s_mostToWait = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan s_betweenLooks = TimeSpan.FromMilliseconds(20);

    /// <summary>The Microsoft.Testing.Platform client keeps the last 65,536 characters that a process printed.</summary>
    private const int LongTrace = 60_000;

    /// <summary>
    /// True when the errors that a process printed say that its stack was full. The runtime writes that, and then every call on the stack,
    /// before it ends the process. The calls of a test framework alone can be longer than what is kept; an exception does not get that long.
    /// </summary>
    public static bool IsOverflow(string? errors) =>
        errors is not null && (errors.Contains("Stack overflow.", StringComparison.Ordinal)
            || (errors.Length >= LongTrace && errors.TrimEnd().Split('\n')[^1].StartsWith("   at ", StringComparison.Ordinal)));

    /// <summary>
    /// True when a process that closed its connection ended because its stack was full. Its exit code and the last of what it printed can
    /// arrive a moment later than the end of the connection.
    /// </summary>
    public static async Task<bool> OverflowedAsync(Func<int?> exitCode, Func<string?> errors)
    {
        var watch = Stopwatch.StartNew();
        TimeSpan? ended = null;
        while (true)
        {
            int? code = exitCode();
            if (code == WindowsExitCode || IsOverflow(errors()))
            {
                return true;
            }

            ended ??= code is null ? null : watch.Elapsed;
            if (code == 0 || watch.Elapsed > s_mostToWait || watch.Elapsed - ended > s_mostToWait / 4)
            {
                return false;
            }

            await Task.Delay(s_betweenLooks).ConfigureAwait(false);
        }
    }

    /// <summary>Sets it for a host whose environment says nothing about it: <paramref name="read"/> gives what it would find there.</summary>
    public static void Enlarge(Func<string, string?> read, Action<string, string> set)
    {
        if (string.IsNullOrEmpty(read(Variable)) && string.IsNullOrEmpty(read(OldVariable)))
        {
            set(Variable, Size);
        }
    }

    /// <summary>
    /// Test hosts that end because their stack is full end at once. Windows Error Reporting keeps such a process for seconds, long enough for
    /// the time limit of its mutant. Processes inherit this from the one that starts them, so it is set here, for this process only: nothing in
    /// Windows' settings changes. The runtime still prints why it ends.
    /// </summary>
    public static void EndWithoutReport()
    {
        if (OperatingSystem.IsWindows())
        {
            _ = SetErrorMode(GetErrorMode() | NoReport);
        }
    }

    /// <summary>SEM_NOGPFAULTERRORBOX.</summary>
    internal const uint NoReport = 0x2;

    [LibraryImport("kernel32")]
    internal static partial uint GetErrorMode();

    [LibraryImport("kernel32")]
    private static partial uint SetErrorMode(uint mode);
}
