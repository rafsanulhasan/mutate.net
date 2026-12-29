using System.Runtime.InteropServices;

namespace MutateNet.Core;

/// <summary>
/// Has Linux end a process that used more CPU time than it could within its time limit. mutate.net stops such a process itself, unless
/// it was killed meanwhile: a test that a mutant made loop would then keep a core busy for ever.
/// </summary>
internal static partial class CpuLimit
{
    private const int CpuTime = 0; // RLIMIT_CPU

    /// <summary>Limits a process that may run for <paramref name="timeout"/>; false when the system does not do that, or the process has ended.</summary>
    public static bool Set(int processId, TimeSpan timeout)
    {
        // Other systems can only limit a process from within.
        if (!OperatingSystem.IsLinux() || !Environment.Is64BitProcess)
        {
            return false;
        }

        ulong seconds = Seconds(timeout, Environment.ProcessorCount);
        var limit = new Limit(seconds, seconds);
        try
        {
            return SetLimit(processId, CpuTime, in limit, IntPtr.Zero) == 0;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return false;
        }
    }

    /// <summary>All cores at work until the time is up, and a second for the stop itself: never reached while mutate.net is there.</summary>
    internal static ulong Seconds(TimeSpan timeout, int cores) => (ulong)Math.Ceiling(Math.Max(0, timeout.TotalSeconds) + 1) * (ulong)cores;

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Limit(ulong Soft, ulong Hard);

    [LibraryImport("libc", EntryPoint = "prlimit")]
    private static partial int SetLimit(int processId, int resource, in Limit limit, IntPtr old);
}
