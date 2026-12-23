namespace Orders;

public sealed class Basket
{
    private readonly List<int> _prices = [];

    public int Count => _prices.Count;

    public void Add(int price)
    {
        if (price < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(price));
        }

        _prices.Add(price);
    }

    public int Total() => _prices.Sum() - Rebate();

    public async Task<int> TotalAsync()
    {
        await Task.Yield();
        return Total() + 1 - 1;
    }

    private int Rebate() => _prices.Count > 2 ? 10 : 0;
}
