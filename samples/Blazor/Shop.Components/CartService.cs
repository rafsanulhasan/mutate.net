namespace Shop.Components;

public sealed record CartItem(string Name, decimal Price, int Quantity);

public sealed class CartService
{
    private readonly List<CartItem> _items = [];

    public event Action? Changed;

    public IReadOnlyList<CartItem> Items => _items;

    public decimal Total => _items.Sum(i => i.Price * i.Quantity);

    public void Add(CartItem item)
    {
        _items.Add(item);
        Changed?.Invoke();
    }

    public void SetQuantity(string name, int quantity)
    {
        int index = _items.FindIndex(i => i.Name == name);
        _items[index] = _items[index] with { Quantity = quantity };
        Changed?.Invoke();
    }

    public void Remove(string name)
    {
        _items.RemoveAll(i => i.Name == name);
        Changed?.Invoke();
    }
}
