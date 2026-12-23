using System.Diagnostics;

namespace MutateNet.Mtp;

/// <summary>
/// Measures how much of the machine a set of test host processes used over a stretch of time: their CPU time over the
/// wall time times the logical cores. Hosts that wait (on the request round trip, fixtures, I/O the tests do) leave
/// cores idle, and more hosts at once then finish sooner.
/// </summary>
internal sealed class CpuWindow
{
    private readonly TimeProvider _time;
    private readonly Func<int, TimeSpan?> _cpuTime;
    private readonly long _start;
    private readonly Dictionary<int, TimeSpan> _before;

    /// <summary>Starts a window over <paramref name="processIds"/>.</summary>
    public CpuWindow(IEnumerable<int> processIds, TimeProvider time, Func<int, TimeSpan?> cpuTime)
    {
        _time = time;
        _cpuTime = cpuTime;
        _start = time.GetTimestamp();
        _before = processIds.Distinct().ToDictionary(id => id, id => cpuTime(id) ?? TimeSpan.Zero);
    }

    /// <summary>The shortest window worth a measurement.</summary>
    public static readonly TimeSpan MinimumWindow = TimeSpan.FromMilliseconds(500);

    /// <summary>
    /// The share of the machine (0 to 1, or more when the cores are shared out unevenly) the processes used since the
    /// window started; null when the window is too short or saw too few requests to say (fewer than two per host).
    /// </summary>
    public double? Utilization(IEnumerable<int> processIds, int minimumRequests, int hosts)
    {
        TimeSpan elapsed = _time.GetElapsedTime(_start);
        if (elapsed < MinimumWindow || minimumRequests < 2 * Math.Max(1, hosts))
        {
            return null;
        }

        TimeSpan used = TimeSpan.Zero;
        foreach (int id in processIds.Distinct())
        {
            if (_cpuTime(id) is { } now)
            {
                used += now - _before.GetValueOrDefault(id);
            }
        }

        return used.TotalMilliseconds / (elapsed.TotalMilliseconds * Environment.ProcessorCount);
    }

    /// <summary>The CPU time a process has used; null when it is gone.</summary>
    public static TimeSpan? CpuTime(int processId)
    {
        try
        {
            using Process process = Process.GetProcessById(processId);
            return process.TotalProcessorTime;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or NotSupportedException or System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }
}
