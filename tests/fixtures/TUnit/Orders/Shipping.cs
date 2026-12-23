namespace Orders;

public static class Shipping
{
    public static readonly int FreeFrom = 50 + 25;

    public static int Percent(int quantity) => quantity >= 100 ? 20 : quantity >= 10 ? 5 : 0;

    public static int Parcels(int items)
    {
        int parcels = 0;
        for (int left = items; left > 0; left -= 10)
        {
            parcels++;
        }

        return parcels;
    }

    public static int Weight(int items, int grams) => items * grams;

    public static bool Untested(int a) => a > 3;
}
