using System.Collections.Concurrent;
using Bank.Application;
using Bank.Domain;

namespace Bank.Infrastructure;

/// <summary>A thread-safe in-memory table with an optional simulated latency.</summary>
public abstract class InMemoryStore<T>(InfrastructureOptions options)
    where T : class
{
    private readonly ConcurrentDictionary<Guid, T> _items = new();

    protected async Task DelayAsync(CancellationToken cancellationToken)
    {
        if (options.Latency > TimeSpan.Zero)
        {
            await Task.Delay(options.Latency, cancellationToken).ConfigureAwait(false);
        }
    }

    protected async Task<T?> FindAsync(Guid id, CancellationToken cancellationToken)
    {
        await DelayAsync(cancellationToken).ConfigureAwait(false);
        return _items.TryGetValue(id, out T? item) ? item : null;
    }

    protected async Task PutAsync(Guid id, T item, CancellationToken cancellationToken)
    {
        await DelayAsync(cancellationToken).ConfigureAwait(false);
        _items[id] = item;
    }

    protected async Task<IReadOnlyList<T>> WhereAsync(Func<T, bool> predicate, CancellationToken cancellationToken)
    {
        await DelayAsync(cancellationToken).ConfigureAwait(false);
        return [.. _items.Values.Where(predicate)];
    }
}

public sealed class InMemoryCustomerRepository(InfrastructureOptions options) : InMemoryStore<Customer>(options), ICustomerRepository
{
    public Task<Customer?> GetAsync(Guid id, CancellationToken cancellationToken = default) => FindAsync(id, cancellationToken);

    public Task AddAsync(Customer customer, CancellationToken cancellationToken = default) => PutAsync(customer.Id, customer, cancellationToken);

    public Task UpdateAsync(Customer customer, CancellationToken cancellationToken = default) => PutAsync(customer.Id, customer, cancellationToken);

    public Task<IReadOnlyList<Customer>> AllAsync(CancellationToken cancellationToken = default) => WhereAsync(_ => true, cancellationToken);
}

public sealed class InMemoryAccountRepository(InfrastructureOptions options) : InMemoryStore<Account>(options), IAccountRepository
{
    public Task<Account?> GetAsync(Guid id, CancellationToken cancellationToken = default) => FindAsync(id, cancellationToken);

    public Task AddAsync(Account account, CancellationToken cancellationToken = default) => PutAsync(account.Id, account, cancellationToken);

    public Task<IReadOnlyList<Account>> ByCustomerAsync(Guid customerId, CancellationToken cancellationToken = default) =>
        WhereAsync(a => a.CustomerId == customerId, cancellationToken);

    public Task<IReadOnlyList<Account>> AllAsync(CancellationToken cancellationToken = default) => WhereAsync(_ => true, cancellationToken);
}

public sealed class InMemoryLedger(InfrastructureOptions options) : InMemoryStore<LedgerEntry>(options), ILedger
{
    public Task PostAsync(LedgerEntry entry, CancellationToken cancellationToken = default) => PutAsync(entry.Id, entry, cancellationToken);

    public async Task<IReadOnlyList<LedgerEntry>> ForAccountAsync(Guid accountId, CancellationToken cancellationToken = default) =>
        [.. (await WhereAsync(e => e.AccountId == accountId, cancellationToken).ConfigureAwait(false)).OrderBy(e => e.BookedAt)];
}

public sealed class InMemoryContractRepository(string product, InfrastructureOptions options) : InMemoryStore<ProductContract>(options), IContractRepository
{
    public string Product { get; } = product;

    public Task AddAsync(ProductContract contract, CancellationToken cancellationToken = default) => PutAsync(contract.Id, contract, cancellationToken);

    public Task<IReadOnlyList<ProductContract>> AllAsync(CancellationToken cancellationToken = default) => WhereAsync(_ => true, cancellationToken);

    public Task<IReadOnlyList<ProductContract>> ByCustomerAsync(Guid customerId, CancellationToken cancellationToken = default) =>
        WhereAsync(c => c.CustomerId == customerId, cancellationToken);
}

/// <summary>Keeps sent notifications, so tests and the back office can read them.</summary>
public sealed class InMemoryNotificationSender : INotificationSender
{
    private readonly ConcurrentQueue<(Guid Customer, string Template, IReadOnlyDictionary<string, string> Values)> _sent = new();

    public IReadOnlyList<(Guid Customer, string Template, IReadOnlyDictionary<string, string> Values)> Sent => [.. _sent];

    public Task SendAsync(Guid customerId, string template, IReadOnlyDictionary<string, string> values, CancellationToken cancellationToken = default)
    {
        _sent.Enqueue((customerId, template, values));
        return Task.CompletedTask;
    }
}

public sealed class StaticExchangeRates : IExchangeRates
{
    private static readonly Dictionary<(string, string), decimal> ToEuro = new()
    {
        [("USD", "EUR")] = 0.92m,
        [("GBP", "EUR")] = 1.17m,
        [("CHF", "EUR")] = 1.05m,
        [("SEK", "EUR")] = 0.087m,
        [("JPY", "EUR")] = 0.0061m,
    };

    public Task<decimal?> RateAsync(string from, string to, CancellationToken cancellationToken = default)
    {
        if (from == to)
        {
            return Task.FromResult<decimal?>(1m);
        }

        decimal? rate = (from, to) switch
        {
            (_, "EUR") when ToEuro.TryGetValue((from, to), out decimal r) => r,
            ("EUR", _) when ToEuro.TryGetValue((to, "EUR"), out decimal r) => Math.Round(1m / r, 6),
            _ when ToEuro.TryGetValue((from, "EUR"), out decimal a) && ToEuro.TryGetValue((to, "EUR"), out decimal b) => Math.Round(a / b, 6),
            _ => null,
        };
        return Task.FromResult(rate);
    }
}

public sealed class Clock(InfrastructureOptions options) : IClock
{
    public DateTimeOffset Now => options.FixedNow ?? DateTimeOffset.UtcNow;
}
