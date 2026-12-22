namespace Pricing;

public static class Discount
{
    public static readonly int FreeShippingFrom = 50 + 25;

    public static int Percent(int quantity) => quantity >= 100 ? 20 : quantity >= 10 ? 5 : 0;

    public static decimal Apply(decimal price, int quantity) => price * quantity * (100 - Percent(quantity)) / 100;

    public static int Steps(int amount)
    {
        int steps = 0;
        for (int left = amount; left > 0; left -= 10)
        {
            steps++;
        }

        return steps;
    }

    public static bool Untested(int a) => a > 3;
}
