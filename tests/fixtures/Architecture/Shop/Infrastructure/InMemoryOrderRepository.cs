using Shop.Application;
using Shop.Domain;

namespace Shop.Infrastructure;

internal sealed class InMemoryOrderRepository : IOrderRepository
{
    private readonly Dictionary<int, Order> _orders = [];

    public Order? Find(int id) => _orders.GetValueOrDefault(id);

    public void Save(Order order) => _orders[order.Id] = order;
}

public static class Repositories
{
    public static IOrderRepository InMemory() => new InMemoryOrderRepository();
}
