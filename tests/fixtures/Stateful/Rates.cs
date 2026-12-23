namespace Stateful;

/// <summary>Loads its table once per process, whichever caller comes first.</summary>
public static class Rates
{
    private static Dictionary<string, int>? s_table;

    public static int Vat(string country)
    {
        s_table ??= Load();
        return s_table[country];
    }

    private static Dictionary<string, int> Load()
    {
        int standard = 20 + 5;
        return new Dictionary<string, int> { ["DK"] = standard, ["SE"] = standard };
    }
}
