using Shop.Api;
using Shop.Infrastructure;
using Shop.Shipping;

namespace Shop.Tests;

public class OrderTests
{
    [Fact]
    public void Large_orders_get_a_discount() => Assert.Equal(180m, new OrderEndpoints(Repositories.InMemory()).Post(1, 200m));

    [Fact]
    public void Small_orders_do_not() => Assert.Equal(100m, new OrderEndpoints(Repositories.InMemory()).Post(1, 100m));

    [Fact]
    public void A_missing_order_is_not_found() => Assert.Equal("not found", new OrderEndpoints(Repositories.InMemory()).Get(7));

    [Fact]
    public void Heavy_parcels() => Assert.True(new Parcel(21).IsHeavy);
}
