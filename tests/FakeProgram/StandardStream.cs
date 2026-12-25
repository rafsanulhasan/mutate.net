using System.Runtime.InteropServices;

namespace MutateNet.Testing;

/// <summary>Closes one of the process's own standard streams. .NET's streams work on a copy, so disposing of them does not.</summary>
internal static partial class StandardStream
{
    /// <summary>Closes standard output (1) or standard error (2).</summary>
    public static void Close(int stream)
    {
        if (OperatingSystem.IsWindows())
        {
            CloseHandle(GetStdHandle(-10 - stream));
        }
        else
        {
            _ = CloseDescriptor(stream);
        }
    }

    [DllImport("libc", EntryPoint = "close")]
    private static extern int CloseDescriptor(int descriptor);

    [DllImport("kernel32")]
    private static extern nint GetStdHandle(int stream);

    [DllImport("kernel32")]
    private static extern bool CloseHandle(nint handle);
}
