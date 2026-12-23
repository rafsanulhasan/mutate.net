namespace Ledger;

/// <summary>Entries waiting to be posted, first in, first out, and the last balance of each account.</summary>
public sealed class Journal
{
    private readonly List<int> _pending = [];
    private readonly Dictionary<string, int> _balances = [];

    public IReadOnlyList<int> Pending => _pending;

    public IReadOnlyDictionary<string, int> Balances => _balances;

    public int Last { get; private set; }

    public void Enqueue(int entry)
    {
        _pending.Add(entry);
    }

    public int? Dequeue()
    {
        if (_pending.Count == 0)
        {
            return null;
        }

        int entry = _pending[0];
        _pending.RemoveAt(0);
        return entry;
    }

    public void SetBalance(string account, int balance)
    {
        _balances[account] = balance;
    }

    /// <summary>Adds, then caps: the order of the two counts.</summary>
    public void Accrue(int interest)
    {
        Last += interest;
        Last = Math.Min(Last, 100);
    }
}
