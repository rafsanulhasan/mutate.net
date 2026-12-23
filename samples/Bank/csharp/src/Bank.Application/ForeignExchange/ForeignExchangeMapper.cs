using System.Globalization;
using Bank.Domain;

namespace Bank.Application.ForeignExchange;

public sealed record ForeignExchangeView(string Reference, string Amount, string Rate, string Tier, string Term, string Status);

public static class ForeignExchangeMapper
{
    public static ForeignExchangeView ToView(ProductContract contract, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(contract);
        string term = contract.TermMonths switch
        {
            0 => "open-ended",
            1 => "1 month",
            < 12 => $"{contract.TermMonths} months",
            _ when contract.TermMonths % 12 == 0 => $"{contract.TermMonths / 12} years",
            _ => $"{contract.TermMonths / 12} years {contract.TermMonths % 12} months",
        };
        string status = contract.IsActiveOn(today) ? "active" : today < contract.StartsOn ? "pending" : "ended";
        return new ForeignExchangeView(
            $"FOR15-{contract.Id.ToString("N", CultureInfo.InvariantCulture)[..8].ToUpperInvariant()}",
            contract.Amount.ToString("N2", CultureInfo.InvariantCulture),
            contract.Rate.ToString("P2", CultureInfo.InvariantCulture),
            contract.Tier.ToString().ToLowerInvariant(),
            term,
            status);
    }

    public static IReadOnlyList<ForeignExchangeView> ToViews(IEnumerable<ProductContract> contracts, DateOnly today) =>
        contracts.OrderByDescending(c => c.Amount).ThenBy(c => c.StartsOn).Select(c => ToView(c, today)).ToList();
}
