namespace MutateNet.Core;

/// <summary>Tells a full disk apart from other I/O errors, so the CLI can say so instead of printing a stack trace.</summary>
public static class DiskSpace
{
    // Windows: ERROR_HANDLE_DISK_FULL (39) and ERROR_DISK_FULL (112), as HRESULTs 0x8007xxxx.
    private const int WindowsHandleDiskFull = unchecked((int)0x80070027);
    private const int WindowsDiskFull = unchecked((int)0x80070070);

    // Unix: .NET puts the errno in HResult; ENOSPC is 28 on Linux and macOS, EDQUOT (quota exceeded) 122 / 69.
    private const int Enospc = 28;
    private const int EdquotLinux = 122;
    private const int EdquotMac = 69;

    /// <summary>True when <paramref name="exception"/>, or one it wraps, is an I/O error for a full disk or quota.</summary>
    public static bool IsDiskFull(Exception? exception)
    {
        for (Exception? e = exception; e is not null; e = e.InnerException)
        {
            if (e is IOException io && IsDiskFullCode(io.HResult))
            {
                return true;
            }

            if (e is AggregateException aggregate && aggregate.InnerExceptions.Any(IsDiskFull))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsDiskFullCode(int hresult) => OperatingSystem.IsWindows()
        ? hresult is WindowsDiskFull or WindowsHandleDiskFull
        : hresult == Enospc || hresult == (OperatingSystem.IsMacOS() ? EdquotMac : EdquotLinux);
}
