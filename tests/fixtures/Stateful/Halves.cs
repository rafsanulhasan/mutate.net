using System.Diagnostics;

namespace Stateful;

/// <summary>Checks what it is given with an assertion, which only fails a test while the process still listens to them.</summary>
public static class Halves
{
    public static int Of(int value)
    {
        Trace.Assert(value >= 0, "A negative number has no half here.");
        return value / 2;
    }
}
