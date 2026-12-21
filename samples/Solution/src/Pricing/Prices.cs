namespace Pricing;

public static class Prices
{
    public static decimal WithTax(decimal net, decimal rate) => net + (net * rate);

    public static decimal Discount(decimal price, int quantity)
    {
        if (quantity >= 10)
        {
            return price * 0.9m;
        }

        return price;
    }

    public static string Label(decimal price) => price > 100 ? "premium" : "standard";
}
