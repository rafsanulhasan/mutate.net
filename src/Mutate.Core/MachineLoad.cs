using System.Diagnostics;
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
    public static TimeSpan? BusyTime()
    {
        try
        {
            return OperatingSystem.IsWindows() ? WindowsBusyTime()
                : OperatingSystem.IsMacOS() ? MacBusyTime()
                : OperatingSystem.IsLinux() ? ParseProcStat(File.ReadLines("/proc/stat").FirstOrDefault())
                : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
    }

    /// <summary>True when more processes could run the machine out of memory.</summary>
    public static bool MemoryIsShort()
    {
        // The figures are those of the last collection; a gen 0 one costs well under a millisecond here.
        GC.Collect(0, GCCollectionMode.Forced, blocking: true);
        GCMemoryInfo memory = GC.GetGCMemoryInfo(GCKind.Any);
        return memory.TotalAvailableMemoryBytes > 0 && memory.MemoryLoadBytes > MemoryLimit * memory.TotalAvailableMemoryBytes;
    }

    /// <summary>Reads the first line of <c>/proc/stat</c>: user, nice, system, idle, iowait, irq, softirq, steal, in 1/100 s.</summary>
    internal static TimeSpan? ParseProcStat(string? line)
    {
        string[] fields = line?.Split(' ', StringSplitOptions.RemoveEmptyEntries) ?? [];
        if (fields.Length < 5 || fields[0] != "cpu")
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

    private static TimeSpan? WindowsBusyTime() =>
        // Kernel time includes idle time.
        GetSystemTimes(out long idle, out long kernel, out long user) ? TimeSpan.FromTicks(kernel + user - idle) : null;

    private static TimeSpan? MacBusyTime()
    {
        const int CpuLoadInfo = 3;
        Span<uint> ticks = stackalloc uint[4];
        uint count = 4;

        // User, system, idle, nice, in 1/100 s.
        return host_statistics(mach_host_self(), CpuLoadInfo, ref MemoryMarshal.GetReference(ticks), ref count) == 0
            ? TimeSpan.FromMilliseconds(((long)ticks[0] + ticks[1] + ticks[3]) * 10)
            : null;
    }

    [LibraryImport("kernel32", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetSystemTimes(out long idleTime, out long kernelTime, out long userTime);

    [LibraryImport("libSystem.dylib")]
    private static partial uint mach_host_self();

    [LibraryImport("libSystem.dylib")]
    private static partial int host_statistics(uint host, int flavor, ref uint info, ref uint count);
}

/// <summary>The share of the cores that was busy since the last question.</summary>
internal sealed class CoreMeter(Func<TimeSpan?> busyTime)
{
    private TimeSpan? _busy = busyTime();
    private long _time = Stopwatch.GetTimestamp();

    /// <summary>0 to 1; null when the system does not tell.</summary>
    public double? Next()
    {
        TimeSpan? before = _busy;
        TimeSpan elapsed = Stopwatch.GetElapsedTime(_time);
        _busy = busyTime();
        _time = Stopwatch.GetTimestamp();
        return _busy is { } now && before is { } then && elapsed > TimeSpan.Zero
            ? Math.Clamp((now - then) / (elapsed * Environment.ProcessorCount), 0, 1)
            : null;
    }
}
