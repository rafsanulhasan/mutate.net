namespace Clock;

public static class Hours
{
    public static int Later(int hour, int by) => hour + by;

    // The tests check it on .NET 11 only.
    public static int Earlier(int hour, int by) => hour - by;

#if NET11_0_OR_GREATER
    public static int Newest() => 10 + 1;
#else
    public static int Older() => 5 * 2;
#endif
}
