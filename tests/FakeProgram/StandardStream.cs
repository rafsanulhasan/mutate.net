using System.Runtime.InteropServices;

namespace MutateNet.Testing;

/// <summary>Closes one of the process's own standard streams. .NET's streams work on copies, and disposing of them leaves those open.</summary>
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
            // Linux names what a descriptor is open on; elsewhere the copies stay.
            const string Descriptors = "/proc/self/fd/";
            string? target = File.ResolveLinkTarget(Descriptors + stream, returnFinalTarget: false)?.Name;
            for (int copy = 3; target is not null && copy < 10; copy++)
            {
                if (File.Exists(Descriptors + copy) && File.ResolveLinkTarget(Descriptors + copy, returnFinalTarget: false)?.Name == target)
                {
                    _ = CloseDescriptor(copy);
                }
            }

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
