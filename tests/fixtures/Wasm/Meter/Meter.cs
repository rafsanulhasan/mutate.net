namespace Meter;

public static class Meter
{
    public static int Add(int a, int b) => a + b;

    public static int Sum(int n)
    {
        int sum = 0;
        for (int i = 0; i < n; i++)
        {
            sum += i;
        }

        return sum;
    }

    public static int Untested(int a) => a * 2;

#if BROWSER
    public static int Pixels(int points) => points * 3;
#else
    public static int Dots(int points) => points - 3;
#endif
}
