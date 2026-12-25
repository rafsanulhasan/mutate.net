using System.Diagnostics;
using System.Globalization;

namespace MutateNet.Cli;

/// <summary>
/// Prints the run's steps so a slow one shows itself: a line when a step starts, "still ..." every few seconds while
/// it runs, and how long it took. With --verbose every line carries the time since the tool started, and details
/// (paths, commands, build output) are printed too.
/// </summary>
internal sealed class StepReporter(TextWriter output, bool verbose, TimeProvider? time = null)
{
    private static readonly TimeSpan s_heartbeat = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan s_showDuration = TimeSpan.FromSeconds(2);
    private readonly Lock _lock = new();
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    public bool Verbose { get; } = verbose;

    /// <summary>Sends the run to a dashboard while it goes on; null when that is off.</summary>
    public LiveReporter? Live { get; set; }

    /// <summary>Time since the process started, so tool start-up (loading the runtime and assemblies) is counted.</summary>
    public static TimeSpan SinceProcessStart() => Since(() =>
    {
        using var self = Process.GetCurrentProcess();
        return self.StartTime;
    });

    /// <summary>The time since a start that some systems do not tell; zero then.</summary>
    internal static TimeSpan Since(Func<DateTime> start)
    {
        try
        {
            return DateTime.Now - start();
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException or System.ComponentModel.Win32Exception)
        {
            return TimeSpan.Zero;
        }
    }

    /// <summary>Writes a line, stamped with the time since start when verbose.</summary>
    public void Line(string text)
    {
        lock (_lock)
        {
            output.WriteLine(Verbose ? string.Create(CultureInfo.InvariantCulture, $"[{SinceProcessStart().TotalSeconds,7:F1}s] {text}") : text);
        }
    }

    /// <summary>Writes a line only when verbose.</summary>
    public void Detail(string text)
    {
        if (Verbose)
        {
            Line("  " + text);
        }
    }

    /// <summary>Runs a step: announces it, reports while it runs, and says how long it took.</summary>
    public async Task<T> StepAsync<T>(string label, Func<Task<T>> work, CancellationToken cancellationToken)
    {
        Line(label);
        Live?.Phase(AfterColon(label));
        long start = _time.GetTimestamp();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        Task heartbeat = HeartbeatAsync(label, start, stop.Token);
        try
        {
            return await work().ConfigureAwait(false);
        }
        finally
        {
            await stop.CancelAsync().ConfigureAwait(false);
            await heartbeat.ConfigureAwait(false);
            TimeSpan elapsed = _time.GetElapsedTime(start);
            if (Verbose || elapsed >= s_showDuration)
            {
                Line(string.Create(CultureInfo.InvariantCulture, $"  finished {Lower(label)} in {elapsed.TotalSeconds:F1} s"));
            }
        }
    }

    private async Task HeartbeatAsync(string label, long start, CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(s_heartbeat, _time);
        try
        {
            while (true)
            {
                await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false);
                Line(string.Create(CultureInfo.InvariantCulture, $"  still {Lower(label)} ({_time.GetElapsedTime(start).TotalSeconds:F0} s)"));
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private static string AfterColon(string label)
    {
        int colon = label.IndexOf(": ", StringComparison.Ordinal);
        return colon >= 0 ? label[(colon + 2)..] : label;
    }

    // "mutate.net 1.0: building X.csproj" -> "building X.csproj"; "Searching ..." -> "searching ...".
    private static string Lower(string label)
    {
        string text = AfterColon(label);
        return text.Length > 0 ? char.ToLowerInvariant(text[0]) + text[1..] : text;
    }
}
