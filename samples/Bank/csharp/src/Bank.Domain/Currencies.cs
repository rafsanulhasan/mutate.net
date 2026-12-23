namespace Bank.Domain;

/// <summary>The currencies the bank holds accounts in.</summary>
public static class Currencies
{
    private static readonly Dictionary<string, int> Places = new(StringComparer.Ordinal)
    {
        ["EUR"] = 2,
        ["USD"] = 2,
        ["GBP"] = 2,
        ["CHF"] = 2,
        ["JPY"] = 0,
        ["SEK"] = 2,
    };

    public const string Default = "EUR";

    public static bool IsSupported(string? code) => code is not null && Places.ContainsKey(code);

    public static int DecimalPlaces(string code) => Places.TryGetValue(code, out int places) ? places : 2;

    public static IReadOnlyCollection<string> All => Places.Keys;
}
