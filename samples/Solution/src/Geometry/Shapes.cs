namespace Geometry;

public static class Shapes
{
    public static int RectangleArea(int width, int height) => width * height;

    public static int Perimeter(int width, int height) => 2 * (width + height);

    public static bool IsSquare(int width, int height) => width == height && width > 0;

    public static int Largest(int a, int b) => a >= b ? a : b;
}
