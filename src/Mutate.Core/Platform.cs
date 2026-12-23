namespace MutateNet.Core;

/// <summary>
/// What differs between Windows and the other platforms. Callers pass <c>OperatingSystem.IsWindows()</c>, so the
/// tests cover both answers on every platform.
/// </summary>
public static class Platform
{
    /// <summary>A program's file name: <c>go</c> is <c>go.exe</c> on Windows.</summary>
    public static string Executable(string program, bool windows) => windows ? program + ".exe" : program;

    /// <summary>How two paths compare: only Windows ignores case.</summary>
    public static StringComparison PathComparison(bool windows) => windows ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    /// <summary>How many processes to run at once when each uses about two cores.</summary>
    public static int HalfTheCores(int cores) => Math.Max(1, cores / 2);
}
