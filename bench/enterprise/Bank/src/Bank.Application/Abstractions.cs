using Bank.Domain;

namespace Bank.Application;

public interface IClock
{
    DateTimeOffset Now { get; }

    DateOnly Today => DateOnly.FromDateTime(Now.UtcDateTime);
}

public interface ICustomerRepository
{
    Task<Customer?> GetAsync(Guid id, CancellationToken cancellationToken = default);

    Task AddAsync(Customer customer, CancellationToken cancellationToken = default);

    Task UpdateAsync(Customer customer, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Customer>> AllAsync(CancellationToken cancellationToken = default);
}

public interface IAccountRepository
{
    Task<Account?> GetAsync(Guid id, CancellationToken cancellationToken = default);

    Task AddAsync(Account account, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Account>> ByCustomerAsync(Guid customerId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Account>> AllAsync(CancellationToken cancellationToken = default);
}

public interface ILedger
{
    Task PostAsync(LedgerEntry entry, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<LedgerEntry>> ForAccountAsync(Guid accountId, CancellationToken cancellationToken = default);
}

public interface INotificationSender
{
    Task SendAsync(Guid customerId, string template, IReadOnlyDictionary<string, string> values, CancellationToken cancellationToken = default);
}

public interface IExchangeRates
{
    Task<decimal?> RateAsync(string from, string to, CancellationToken cancellationToken = default);
}

/// <summary>A product held by a customer, kept by the product's own repository.</summary>
public sealed record ProductContract(Guid Id, Guid CustomerId, Guid AccountId, string Product, decimal Amount, int TermMonths, decimal Rate, ProductTier Tier, DateOnly StartsOn)
{
    public DateOnly EndsOn => TermMonths == 0 ? DateOnly.MaxValue : StartsOn.AddMonths(TermMonths);

    public bool IsActiveOn(DateOnly day) => day >= StartsOn && day < EndsOn;
}

public interface IContractRepository
{
    string Product { get; }

    Task AddAsync(ProductContract contract, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ProductContract>> AllAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ProductContract>> ByCustomerAsync(Guid customerId, CancellationToken cancellationToken = default);
}

/// <summary>A product that takes part in month-end processing.</summary>
public interface IMonthEndParticipant
{
    string Product { get; }

    Task<MonthEndResult> ApplyMonthEndAsync(DateOnly monthEnd, CancellationToken cancellationToken = default);
}

public sealed record MonthEndResult(string Product, int Contracts, decimal Credited, decimal Charged)
{
    public decimal Net => Credited - Charged;
}
