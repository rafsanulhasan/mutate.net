using MutateNet.Core;

namespace MutateNet.Dashboard;

/// <summary>The runs that send their results while they go on. They live in memory: what lasts is the report at their end.</summary>
internal sealed class LiveRuns(TimeProvider time)
{
    /// <summary>How long a run whose connection broke may take to come back.</summary>
    public static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    private const int MaxRuns = 50;
    private const int MaxResults = 20_000;
    private const int LatestResults = 500;
    private static readonly TimeSpan s_kept = TimeSpan.FromHours(1);
    private readonly Lock _lock = new();
    private readonly Dictionary<string, Entry> _runs = new(StringComparer.Ordinal);

    private sealed class Entry
    {
        public required LiveRunView View { get; set; }

        /// <summary>The connection it comes over.</summary>
        public required string Connection { get; set; }

        public List<LiveResult> Results { get; } = [];
    }

    /// <summary>Told of every change, in order. It must not block.</summary>
    public event Action<LiveRunNews>? Changed;

    /// <summary>Begins a run, or takes it up again after its connection broke. False when there are too many.</summary>
    public bool Start(LiveRunStart start, string connection)
    {
        lock (_lock)
        {
            Tidy();
            if (_runs.TryGetValue(start.Id, out Entry? known))
            {
                if (known.View.Run.Project != start.Project || known.View.State == LiveState.Ended)
                {
                    return false;
                }

                known.Connection = connection;
                Set(known, known.View with { State = LiveState.Running }, []);
                return true;
            }

            if (_runs.Values.Count(r => r.View.Active) >= MaxRuns)
            {
                return false;
            }

            var entry = new Entry { View = new LiveRunView(start, LiveState.Running, "starting", 0, 0, LiveCounts.None, null, time.GetUtcNow()), Connection = connection };
            _runs[start.Id] = entry;
            Set(entry, entry.View, []);
            return true;
        }
    }

    /// <summary>Takes news from the connection that a run came over; anything else is ignored.</summary>
    public void Update(LiveRunUpdate update, string connection)
    {
        lock (_lock)
        {
            if (Find(update.Id, connection) is { } entry)
            {
                entry.Results.AddRange(update.Results);
                if (entry.Results.Count > MaxResults)
                {
                    entry.Results.RemoveRange(0, entry.Results.Count - MaxResults);
                }

                Set(entry, entry.View with { State = LiveState.Running, Phase = update.Phase, Done = update.Done, ToTest = update.ToTest, Counts = update.Counts }, update.Results);
            }
        }
    }

    /// <summary>Ends a run.</summary>
    public void End(LiveRunEnd end, string connection)
    {
        lock (_lock)
        {
            if (Find(end.Id, connection) is { } entry)
            {
                Set(entry, entry.View with { State = LiveState.Ended, ExitCode = end.ExitCode }, []);
            }
        }
    }

    /// <summary>Gives the runs of a broken connection a while to come back, and then gives them up.</summary>
    public async Task DisconnectedAsync(string connection)
    {
        if (!Move(connection, LiveState.Running, LiveState.Waiting))
        {
            return;
        }

        await Task.Delay(Patience, time).ConfigureAwait(false);
        Move(connection, LiveState.Waiting, LiveState.Lost);
    }

    /// <summary>The runs that go on and those that ended lately, newest first.</summary>
    public IReadOnlyList<LiveRunView> List()
    {
        lock (_lock)
        {
            Tidy();
            return [.. _runs.Values.Select(r => r.View).OrderByDescending(v => v.Run.StartedAt)];
        }
    }

    /// <summary>A run with its latest results and every survivor, or null.</summary>
    public LiveRunDetails? Get(string id)
    {
        lock (_lock)
        {
            return _runs.TryGetValue(id, out Entry? entry)
                ? new LiveRunDetails(entry.View, [.. entry.Results.Where((r, i) => i >= entry.Results.Count - LatestResults || r.Status == nameof(MutantStatus.Survived))])
                : null;
        }
    }

    private Entry? Find(string id, string connection) =>
        _runs.TryGetValue(id, out Entry? entry) && entry.Connection == connection && entry.View.State != LiveState.Ended ? entry : null;

    private bool Move(string connection, LiveState from, LiveState to)
    {
        lock (_lock)
        {
            Entry[] moved = [.. _runs.Values.Where(r => r.Connection == connection && r.View.State == from)];
            foreach (Entry entry in moved)
            {
                Set(entry, entry.View with { State = to }, []);
            }

            return moved.Length > 0;
        }
    }

    private void Set(Entry entry, LiveRunView view, IReadOnlyList<LiveResult> results)
    {
        entry.View = view with { ChangedAt = time.GetUtcNow() };
        Changed?.Invoke(new LiveRunNews(entry.View, results));
    }

    private void Tidy()
    {
        DateTimeOffset now = time.GetUtcNow();
        foreach (Entry old in _runs.Values.Where(r => !r.View.Active).OrderByDescending(r => r.View.ChangedAt).Where((r, i) => i >= MaxRuns || now - r.View.ChangedAt > s_kept).ToList())
        {
            _runs.Remove(old.View.Run.Id);
        }
    }
}
