using Geometry;
using Pricing;

namespace Shop.Tests;

public class ShopTests
{
    [Fact]
    public void A_floor_is_priced_by_its_area() => Assert.Equal(60m, Prices.WithTax(Shapes.RectangleArea(5, 10), 0.2m));

    [Fact]
    public void A_fence_follows_the_perimeter() => Assert.Equal(14, Shapes.Perimeter(3, 4));

    [Fact]
    public void One_item_pays_full_price() => Assert.Equal(50m, Prices.Discount(50m, 1));

    [Fact]
    public void Expensive_items_are_premium() => Assert.Equal("premium", Prices.Label(150m));
}
