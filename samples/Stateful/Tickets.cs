namespace Stateful;

/// <summary>Numbers that never start over within a process.</summary>
public static class Tickets
{
    private static int s_last;

    public static int Next()
    {
        s_last = s_last + 1;
        return s_last;
    }
}
