using System.Collections.Concurrent;

namespace Ledger;

/// <summary>Counts that many threads update at once.</summary>
public sealed class Counters
{
    private readonly object _gate = new();
    private readonly ConcurrentDictionary<int, int> _byAccount = new();
    private int _posted;
    private int _total;

    public int Posted => _posted;

    public int Total => _total;

    public IReadOnlyDictionary<int, int> ByAccount => _byAccount;

    public void Post()
    {
        Interlocked.Increment(ref _posted);
    }

    public void Add(int amount)
    {
        lock (_gate)
        {
            _total += amount;
        }
    }

    public int CountFor(int account) => _byAccount.AddOrUpdate(account, 1, (_, n) => n + 1);
}
