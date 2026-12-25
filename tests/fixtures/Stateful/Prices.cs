namespace Stateful;

/// <summary>Remembers each price once it was asked for.</summary>
public static class Prices
{
    private static readonly Dictionary<string, int> s_prices = [];

    public static int Of(string item)
    {
        if (s_prices.TryGetValue(item, out int known))
        {
            return known;
        }

        int price = item.Length * 100;
        s_prices[item] = price;
        return price;
    }
}
