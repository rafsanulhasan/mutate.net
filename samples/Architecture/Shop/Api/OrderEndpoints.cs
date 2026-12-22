using Shop.Application;
using Shop.Application.Handlers;

namespace Shop.Api;

public sealed class OrderEndpoints(IOrderRepository orders)
{
    public decimal Post(int id, decimal total) => new PlaceOrderHandler(orders).Handle(id, total);

    public string Get(int id) => new FindOrderHandler(orders).Handle(id) is null ? "not found" : "found";
}
