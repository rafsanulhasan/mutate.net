using Shop.Domain;

namespace Shop.Application.Handlers;

public sealed class PlaceOrderHandler(IOrderRepository orders)
{
    public decimal Handle(int id, decimal total)
    {
        var order = new Order(id, total);
        orders.Save(order);
        return order.Discounted();
    }
}

public sealed class FindOrderHandler(IOrderRepository orders)
{
    public Order? Handle(int id) => orders.Find(id);
}
