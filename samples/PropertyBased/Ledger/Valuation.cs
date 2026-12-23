namespace Ledger;

public static class Valuation
{
    /// <summary>The value of the positions, rounded to cents.</summary>
    public static double Total(IReadOnlyList<double> prices, double rate)
    {
        double sum = 0;
        foreach (double price in prices)
        {
            sum += price * rate;
        }

        return Math.Round(sum, 2, MidpointRounding.ToEven);
    }

    /// <summary>The most one unit could have gained: bought on one day, sold on a later one.</summary>
    public static int BestTrade(int[] prices)
    {
        int best = 0;
        int lowest = int.MaxValue;
        foreach (int price in prices)
        {
            lowest = Math.Min(lowest, price);
            best = Math.Max(best, price - lowest);
        }

        return best;
    }

    /// <summary>The same by trying every pair of days: slow, and plainly right.</summary>
    public static int BestTradeOfAllPairs(int[] prices)
    {
        int best = 0;
        for (int buy = 0; buy < prices.Length; buy++)
        {
            for (int sell = buy; sell < prices.Length; sell++)
            {
                best = Math.Max(best, prices[sell] - prices[buy]);
            }
        }

        return best;
    }
}
