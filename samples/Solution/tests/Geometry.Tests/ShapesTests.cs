using Geometry;

namespace Geometry.Tests;

public class ShapesTests
{
    [Fact]
    public void Area_multiplies() => Assert.Equal(6, Shapes.RectangleArea(2, 3));

    [Fact]
    public void A_square_has_equal_sides() => Assert.True(Shapes.IsSquare(3, 3));

    [Fact]
    public void A_rectangle_is_not_a_square() => Assert.False(Shapes.IsSquare(2, 3));
}
