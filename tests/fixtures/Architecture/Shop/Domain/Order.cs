namespace Shop.Domain;

public sealed class Order(int id, decimal total)
{
    public int Id { get; } = id;

    public decimal Total { get; } = total;

    public decimal Discounted() => Total > 100 ? Total * 0.9m : Total;
}

public sealed record Customer(string Name);
