using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace MutateNet.Core;

/// <summary>One line of a <see cref="RunTimings"/> breakdown: a phase or an activity, how often it happened and how long it took.</summary>
/// <param name="Name">The phase, such as <c>build</c>, <c>host start</c> or <c>mutant request</c>.</param>
/// <param name="Total">Time summed over every occurrence. Occurrences that ran at the same time (several hosts) add up, so this can exceed the wall clock.</param>
/// <param name="Count">How many times it happened.</param>
/// <param name="Max">The longest single occurrence.</param>
/// <param name="Note">Extra detail, such as files and bytes copied; null when there is none.</param>
public sealed record TimingEntry(string Name, TimeSpan Total, int Count, TimeSpan Max, string? Note = null)
{
    /// <summary>The mean of one occurrence.</summary>
    public TimeSpan Mean => Count == 0 ? TimeSpan.Zero : TimeSpan.FromTicks(Total.Ticks / Count);
}

/// <summary>
/// Collects where a run spends its time, beyond the build phases <see cref="PhaseTimings"/> records: building the test
/// projects, the sandbox copy, test host start-ups, discovery, the coverage pass, each run request against a mutant and
/// the reports. Safe to record from several threads. <c>--timings</c> prints it; the report's phases carry it too.
/// </summary>
public sealed class RunTimings
{
    private readonly Lock _lock = new();
    private readonly List<string> _order = [];
    private readonly Dictionary<string, (TimeSpan Total, int Count, TimeSpan Max, string? Note)> _entries = new(StringComparer.Ordinal);

    /// <summary>Records one occurrence of <paramref name="name"/>.</summary>
    public void Add(string name, TimeSpan duration, int count = 1)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        lock (_lock)
        {
            if (!_entries.TryGetValue(name, out var entry))
            {
                _order.Add(name);
                entry = (TimeSpan.Zero, 0, TimeSpan.Zero, null);
            }

            _entries[name] = (entry.Total + duration, entry.Count + count, duration > entry.Max ? duration : entry.Max, entry.Note);
        }
    }

    /// <summary>Sets the note shown beside <paramref name="name"/> (created with no time if it is not there yet).</summary>
    public void Note(string name, string note)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        lock (_lock)
        {
            if (!_entries.TryGetValue(name, out var entry))
            {
                _order.Add(name);
                entry = (TimeSpan.Zero, 0, TimeSpan.Zero, null);
            }

            _entries[name] = entry with { Note = note };
        }
    }

    /// <summary>Starts timing one occurrence of <paramref name="name"/>; dispose the result to record it.</summary>
    public Scope Measure(string name) => new(this, name, Stopwatch.GetTimestamp());

    /// <summary>The entries so far, in the order they were first recorded.</summary>
    public IReadOnlyList<TimingEntry> Entries
    {
        get
        {
            lock (_lock)
            {
                return [.. _order.Select(n => new TimingEntry(n, _entries[n].Total, _entries[n].Count, _entries[n].Max, _entries[n].Note))];
            }
        }
    }

    /// <summary>The entry named <paramref name="name"/>, or null.</summary>
    public TimingEntry? this[string name] => Entries.FirstOrDefault(e => e.Name == name);

    /// <summary>
    /// The breakdown as aligned text lines: name, total, count, mean and longest, then the note. Totals of activities
    /// that ran on several hosts at once add up, so the lines need not sum to the wall clock.
    /// </summary>
    public string Format(string indent = "  ") => Format(Entries, indent);

    /// <summary>Formats <paramref name="entries"/> like <see cref="Format(string)"/>.</summary>
    public static string Format(IEnumerable<TimingEntry> entries, string indent = "  ")
    {
        ArgumentNullException.ThrowIfNull(entries);
        var text = new StringBuilder();
        foreach (TimingEntry entry in entries)
        {
            text.Append(indent).Append(CultureInfo.InvariantCulture, $"{entry.Name,-22} {Ms(entry.Total),10}");
            if (entry.Count > 1)
            {
                text.Append(CultureInfo.InvariantCulture, $"   {entry.Count,6} x   mean {Ms(entry.Mean),8}   max {Ms(entry.Max),8}");
            }

            if (entry.Note is { } note)
            {
                text.Append("   ").Append(note);
            }

            text.AppendLine();
        }

        return text.ToString();
    }

    private static string Ms(TimeSpan span) => string.Create(CultureInfo.InvariantCulture, $"{span.TotalMilliseconds:F0} ms");

    /// <summary>Records an occurrence when disposed.</summary>
    public readonly struct Scope(RunTimings owner, string name, long start) : IDisposable
    {
        /// <inheritdoc />
        public void Dispose() => owner.Add(name, Stopwatch.GetElapsedTime(start));
    }
}
