using Bank.Domain;

namespace Bank.Application.MonthEnd;

public sealed record MonthEndReport(DateOnly MonthEnd, IReadOnlyList<MonthEndResult> Products, TimeSpan Duration)
{
    public decimal TotalCredited => Products.Sum(p => p.Credited);

    public decimal TotalCharged => Products.Sum(p => p.Charged);

    public int Contracts => Products.Sum(p => p.Contracts);

    public MonthEndResult? Largest => Products.OrderByDescending(p => Math.Abs(p.Net)).FirstOrDefault();
}

/// <summary>Runs month-end processing over every product, one after the other.</summary>
public sealed class MonthEndProcessor(IEnumerable<IMonthEndParticipant> participants, IClock clock)
{
    public async Task<MonthEndReport> RunAsync(DateOnly monthEnd, CancellationToken cancellationToken = default)
    {
        if (monthEnd.AddDays(1).Day != 1)
        {
            throw new ArgumentException("Month-end processing runs on the last day of a month.", nameof(monthEnd));
        }

        DateTimeOffset started = clock.Now;
        var results = new List<MonthEndResult>();
        foreach (IMonthEndParticipant participant in participants.OrderBy(p => p.Product, StringComparer.Ordinal))
        {
            results.Add(await participant.ApplyMonthEndAsync(monthEnd, cancellationToken).ConfigureAwait(false));
        }

        return new MonthEndReport(monthEnd, results, clock.Now - started);
    }

    public static DateOnly LastDayOf(int year, int month) => new DateOnly(year, month, 1).AddMonths(1).AddDays(-1);
}
