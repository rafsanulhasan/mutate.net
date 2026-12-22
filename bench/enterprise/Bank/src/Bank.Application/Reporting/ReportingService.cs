using Bank.Domain;

namespace Bank.Application.Reporting;

public sealed record ExposureLine(string Product, int Contracts, decimal Amount, decimal AverageRate);

/// <summary>Portfolio figures across products, for management reports.</summary>
public sealed class ReportingService(IEnumerable<IContractRepository> stores, ICustomerRepository customers, IClock clock)
{
    public async Task<IReadOnlyList<ExposureLine>> ExposureAsync(CancellationToken cancellationToken = default)
    {
        var lines = new List<ExposureLine>();
        foreach (IContractRepository store in stores.OrderBy(s => s.Product, StringComparer.Ordinal))
        {
            IReadOnlyList<ProductContract> active = [.. (await store.AllAsync(cancellationToken).ConfigureAwait(false)).Where(c => c.IsActiveOn(clock.Today))];
            if (active.Count == 0)
            {
                continue;
            }

            decimal amount = active.Sum(c => c.Amount);
            decimal weighted = amount == 0m ? 0m : active.Sum(c => c.Rate * c.Amount) / amount;
            lines.Add(new ExposureLine(store.Product, active.Count, amount, Math.Round(weighted, 4)));
        }

        return lines;
    }

    public async Task<IReadOnlyDictionary<RiskRating, decimal>> ExposureByRiskAsync(CancellationToken cancellationToken = default)
    {
        IReadOnlyList<Customer> all = await customers.AllAsync(cancellationToken).ConfigureAwait(false);
        Dictionary<Guid, RiskRating> risk = all.ToDictionary(c => c.Id, c => c.Risk);
        var totals = new Dictionary<RiskRating, decimal>();
        foreach (IContractRepository store in stores)
        {
            foreach (ProductContract contract in await store.AllAsync(cancellationToken).ConfigureAwait(false))
            {
                RiskRating rating = risk.TryGetValue(contract.CustomerId, out RiskRating r) ? r : RiskRating.High;
                totals[rating] = totals.GetValueOrDefault(rating) + contract.Amount;
            }
        }

        return totals;
    }

    public async Task<IReadOnlyList<(Guid Customer, decimal Amount)>> TopCustomersAsync(int count, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);
        var amounts = new Dictionary<Guid, decimal>();
        foreach (IContractRepository store in stores)
        {
            foreach (ProductContract contract in await store.AllAsync(cancellationToken).ConfigureAwait(false))
            {
                amounts[contract.CustomerId] = amounts.GetValueOrDefault(contract.CustomerId) + contract.Amount;
            }
        }

        return [.. amounts.OrderByDescending(p => p.Value).ThenBy(p => p.Key).Take(count).Select(p => (p.Key, p.Value))];
    }
}
