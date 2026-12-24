using System.Globalization;
using System.Runtime.InteropServices;

namespace MutateNet.Core;

/// <summary>
/// How busy the whole machine is, for <see cref="SchedulerOptions.AddWhenIdle"/>. It looks at the machine, not at the
/// test processes: Rust and Go start one per mutant, too short-lived to add up, and cores that other programs keep busy
/// are not free either.
/// </summary>
internal static partial class MachineLoad
{
    /// <summary>The share of physical memory (or of the container's limit) above which no process is added.</summary>
    private const double MemoryLimit = 0.7;

    /// <summary>The CPU time all cores together have spent busy since the machine started; null when the system does not tell.</summary>
    public static TimeSpan? BusyTime() => BusyTime(OperatingSystem.IsWindows(), OperatingSystem.IsMacOS());

    /// <summary>Asks the system the way Windows, macOS or the others (Linux: <paramref name="procStat"/>) answer it.</summary>
    internal static TimeSpan? BusyTime(bool windows, bool macOS, string procStat = "/proc/stat")
    {
        try
        {
            return windows ? WindowsBusyTime(GetSystemTimes)
                : macOS ? MacBusyTime(HostCpuTicks)
                : ParseProcStat(File.ReadLines(procStat).FirstOrDefault());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
    }

    /// <summary>True when more processes could run the machine out of memory.</summary>
    public static bool MemoryIsShort() => Memory().IsOver(MemoryLimit);

    /// <summary>The memory of the machine (or of the container) as it is now.</summary>
    internal static MemoryUse Memory()
    {
        // The figures are those of the last collection; a gen 0 one costs well under a millisecond here.
        GC.Collect(0);
        GCMemoryInfo memory = GC.GetGCMemoryInfo(GCKind.Any);
        // In a container the runtime calls only 75% of the limit available, but counts its load against all of it. The
        // threshold, 90% or more of the limit, is as close to it as the runtime tells.
        return new MemoryUse(memory.MemoryLoadBytes, Math.Max(memory.TotalAvailableMemoryBytes, memory.HighMemoryLoadThresholdBytes));
    }

    /// <summary>Reads the first line of <c>/proc/stat</c>: user, nice, system, idle, iowait, irq, softirq, steal, in 1/100 s.</summary>
    internal static TimeSpan? ParseProcStat(string? line)
    {
        if (line?.Split(' ', StringSplitOptions.RemoveEmptyEntries) is not { Length: >= 5 } fields || fields[0] != "cpu")
        {
            return null;
        }

        long busy = 0;
        for (int i = 1; i < Math.Min(fields.Length, 9); i++)
        {
            if (!long.TryParse(fields[i], NumberStyles.None, CultureInfo.InvariantCulture, out long ticks))
            {
                return null;
            }

            // A core that waits for the disk is as free as an idle one.
            busy += i is 4 or 5 ? 0 : ticks;
        }

        return TimeSpan.FromMilliseconds(busy * 10);
    }

    /// <summary>The system's times since it started, in 1/10,000,000 s; false when it does not tell.</summary>
    internal delegate bool SystemTimes(out long idle, out long kernel, out long user);

    internal static TimeSpan? WindowsBusyTime(SystemTimes read) =>
        // Kernel time includes idle time.
        read(out long idle, out long kernel, out long user) ? TimeSpan.FromTicks(kernel + user - idle) : null;

    /// <summary>Fills in the user, system, idle and nice time since the system started, in 1/100 s; 0 when it could.</summary>
    internal delegate int CpuTicks(Span<uint> ticks);

    internal static TimeSpan? MacBusyTime(CpuTicks read)
    {
        Span<uint> ticks = stackalloc uint[4];
        return read(ticks) == 0 ? TimeSpan.FromMilliseconds(((long)ticks[0] + ticks[1] + ticks[3]) * 10) : null;
    }

    private static int HostCpuTicks(Span<uint> ticks)
    {
        const int CpuLoadInfo = 3;
        uint count = (uint)ticks.Length;
        return host_statistics(mach_host_self(), CpuLoadInfo, ref MemoryMarshal.GetReference(ticks), ref count);
    }

    [LibraryImport("kernel32", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetSystemTimes(out long idleTime, out long kernelTime, out long userTime);

    [LibraryImport("libSystem.dylib")]
    private static partial uint mach_host_self();

    [LibraryImport("libSystem.dylib")]
    private static partial int host_statistics(uint host, int flavor, ref uint info, ref uint count);
}

/// <summary>Bytes of memory in use, of how many there are (0 when the system does not tell).</summary>
internal readonly record struct MemoryUse(long Used, long Total)
{
    /// <summary>True when more than <paramref name="limit"/> (0 to 1) of the memory is in use.</summary>
    public bool IsOver(double limit) => Total > 0 && Used > limit * Total;
}

/// <summary>Measures from when it is made which share of the <paramref name="cores"/> is busy.</summary>
internal sealed class CoreMeter(Func<TimeSpan?> busyTime, int cores, TimeProvider clock)
{
    private readonly TimeSpan? _busy = busyTime();
    private readonly long _start = clock.GetTimestamp();

    /// <summary>The share so far, 0 to 1; null when the system does not tell.</summary>
    public double? Read()
    {
        TimeSpan elapsed = clock.GetElapsedTime(_start);
        return busyTime() is { } now && _busy is { } then && elapsed > TimeSpan.Zero
            ? Math.Clamp((now - then) / (elapsed * cores), 0, 1)
            : null;
    }
}
