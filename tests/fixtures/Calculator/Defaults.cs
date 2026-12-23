namespace Calculator;

public static class Defaults
{
    // Runs once per process, when a test first reads it.
    public static readonly int Limit = 2 * 50;

    public static int Clamped(int value) => Calc.Clamp(value, 0, Limit);
}
