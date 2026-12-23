namespace Stateful;

public static class Work
{
    public static int Twice(int value) => value * 2;

    public static int AtLeastZero(int value) => value > 0 ? value : 0;

    /// <summary>Takes a while, so it is still running when a fast test fails.</summary>
    public static int Slowly(int steps)
    {
        int total = 0;
        foreach (int step in Enumerable.Range(1, steps))
        {
            Thread.Sleep(20);
            total = total + step;
        }

        return total;
    }
}
