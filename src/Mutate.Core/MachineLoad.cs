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
    internal static MemoryUse Memory() => Memory(generation => GC.Collect(generation, GCCollectionMode.Forced, blocking: true), static () =>
    {
        GCMemoryInfo memory = GC.GetGCMemoryInfo(GCKind.Any);
        // In a container the runtime calls only 75% of the limit available, but counts its load against all of it. The
        // threshold, 90% or more of the limit, is as close to it as the runtime tells.
        long total = Math.Max(memory.TotalAvailableMemoryBytes, memory.HighMemoryLoadThresholdBytes);
        return (memory.Index, new MemoryUse(Math.Max(0, memory.MemoryLoadBytes - FileCache(total)), total));
    });

    /// <summary>
    /// What the runtime counts as in use in a Linux container although the system takes it back when it is needed: files read
    /// more than once. Builds and test processes read the same assemblies over and over.
    /// </summary>
    private static long FileCache(long total) => OperatingSystem.IsLinux() ? FileCache(total, "/proc", "/sys/fs/cgroup") : 0;

    internal static long FileCache(long total, string proc, string cgroups)
    {
        try
        {
            // Without a limit of its own the process has the machine's memory, and there the runtime leaves such files out.
            if (Field(File.ReadLines(Path.Combine(proc, "meminfo")), "MemTotal:") is not { } kilobytes || total >= kilobytes * 1024 * 0.88)
            {
                return 0;
            }

            // Version 1 has a line "5:memory:/path", version 2 "0::/path". In a container the path can be that outside of it.
            foreach (string[] group in File.ReadLines(Path.Combine(proc, "self", "cgroup")).Select(l => l.Split(':', 3)).Where(g => g is [_, "" or "memory", _]))
            {
                string root = group[1].Length == 0 ? cgroups : Path.Combine(cgroups, "memory");
                string prefix = group[1].Length == 0 ? "" : "total_";
                string? file = new[] { Path.Join(root, group[2], "memory.stat"), Path.Join(root, "memory.stat") }.FirstOrDefault(File.Exists);
                if (file is not null && File.ReadAllLines(file) is var lines && Field(lines, prefix + "active_file") is { } active)
                {
                    // Code that runs is mapped from such files, and has to stay.
                    return Math.Max(0, active - (Field(lines, prefix + (prefix.Length == 0 ? "file_mapped" : "mapped_file")) ?? 0));
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // As much as the runtime says, then.
        }

        return 0;
    }

    /// <summary>The number behind a name in a file of lines such as <c>MemTotal:  16087 kB</c>.</summary>
    private static long? Field(IEnumerable<string> lines, string name) =>
        lines.Select(l => l.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries)).FirstOrDefault(f => f.Length > 1 && f[0] == name) is { } fields
        && long.TryParse(fields[1], NumberStyles.None, CultureInfo.InvariantCulture, out long value) ? value : null;

    /// <summary>What would come free if a process ended; 0 when it has.</summary>
    public static long MemoryOf(int processId) => MemoryOf(processId, "/proc");

    /// <summary>The most memory that a process had so far; 0 when it has ended.</summary>
    public static long PeakMemoryOf(int processId) => MemoryOf(processId, "/proc", peak: true);

    internal static long MemoryOf(int processId, string proc, bool peak = false)
    {
        try
        {
            // The working set holds the code too, which all processes of a kind share.
            string status = Path.Combine(proc, processId.ToString(CultureInfo.InvariantCulture), "status");
            if (File.Exists(status) && Field(File.ReadAllLines(status), peak ? "VmHWM:" : "RssAnon:") is { } kilobytes)
            {
                return kilobytes * 1024;
            }

            if (OperatingSystem.IsWindows())
            {
                return WindowsWorkingSet(processId, peak);
            }

            using Process process = Process.GetProcessById(processId);
            return peak ? Math.Max(process.PeakWorkingSet64, process.WorkingSet64) : process.WorkingSet64;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or IOException or System.ComponentModel.Win32Exception)
        {
            return 0;
        }
    }

    /// <summary>
    /// The working set of one process. <see cref="Process.WorkingSet64"/> has Windows list every process and thread there is, which takes
    /// milliseconds, and each test process that starts asks for all that run: with 32 of them that adds up to seconds.
    /// </summary>
    private static long WindowsWorkingSet(int processId, bool peak)
    {
        const uint QueryLimitedInformation = 0x1000;
        nint process = OpenProcess(QueryLimitedInformation, false, (uint)processId);
        if (process == 0)
        {
            return 0;
        }

        try
        {
            var counters = new ProcessMemoryCounters { Size = (uint)Marshal.SizeOf<ProcessMemoryCounters>() };
            return K32GetProcessMemoryInfo(process, ref counters, counters.Size) ? (long)(peak ? counters.PeakWorkingSetSize : counters.WorkingSetSize) : 0;
        }
        finally
        {
            CloseHandle(process);
        }
    }

    /// <summary>Collects a generation, and reads the figures of the last collection that ended with its number (0: none has).</summary>
    internal static MemoryUse Memory(Action<int> collect, Func<(long Collection, MemoryUse Memory)> read)
    {
        // The figures are those of the last collection; a gen 0 one costs well under a millisecond here.
        collect(0);
        (long collection, MemoryUse memory) = read();
        if (collection == 0)
        {
            // The runtime can turn the first collection of a process into a full one in the background. Until that ends
            // it says that nothing is in use, so wait for one.
            collect(2);
            (_, memory) = read();
        }

        return memory;
    }

    /// <summary>How many processes Linux has ended because memory ran out since it started; null when the system does not tell.</summary>
    public static long? OutOfMemoryKills() => OutOfMemoryKills("/proc/vmstat");

    internal static long? OutOfMemoryKills(string vmstat)
    {
        try
        {
            return File.Exists(vmstat)
                && File.ReadLines(vmstat).FirstOrDefault(l => l.StartsWith("oom_kill ", StringComparison.Ordinal)) is { } line
                && long.TryParse(line.AsSpan("oom_kill ".Length), NumberStyles.None, CultureInfo.InvariantCulture, out long kills)
                ? kills
                : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// Has Linux end this process, and those it starts, before others when memory runs out. A test process can be replaced; mutate.net
    /// takes the run with it. Other systems have no such setting.
    /// </summary>
    public static void EndFirst(int processId) => EndFirst(string.Create(CultureInfo.InvariantCulture, $"/proc/{processId}/oom_score_adj"));

    internal static void EndFirst(string file)
    {
        try
        {
            if (File.Exists(file))
            {
                File.WriteAllText(file, "800");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // It has ended, or it is not ours to change.
        }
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

    /// <summary>PROCESS_MEMORY_COUNTERS.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessMemoryCounters
    {
        public uint Size;
        public uint PageFaultCount;
        public nuint PeakWorkingSetSize;
        public nuint WorkingSetSize;
        public nuint QuotaPeakPagedPoolUsage;
        public nuint QuotaPagedPoolUsage;
        public nuint QuotaPeakNonPagedPoolUsage;
        public nuint QuotaNonPagedPoolUsage;
        public nuint PagefileUsage;
        public nuint PeakPagefileUsage;
    }

    [LibraryImport("kernel32")]
    private static partial nint OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inheritHandle, uint processId);

    [LibraryImport("kernel32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool K32GetProcessMemoryInfo(nint process, ref ProcessMemoryCounters counters, uint size);

    [LibraryImport("kernel32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(nint handle);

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
