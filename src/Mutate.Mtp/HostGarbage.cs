namespace MutateNet.Mtp;

/// <summary>
/// Keeps the memory of test hosts small. The runtime lets a process allocate about as much as the processor's last-level cache
/// holds before it collects garbage, 260 MB on some servers. Many hosts run side by side and share that cache, so
/// waiting that long costs each of them memory and saves no time.
/// </summary>
internal static class HostGarbage
{
    /// <summary>The runtime's setting for how much is allocated between two collections, a hexadecimal number of bytes.</summary>
    internal const string Variable = "DOTNET_GCgen0size";

    /// <summary>16 MB. On the Bank sample 8 MB saves little more memory and takes longer.</summary>
    internal const string Size = "0x1000000";

    private const string OldVariable = "COMPlus_GCgen0size";

    /// <summary>Limits a host whose environment says nothing about it: <paramref name="read"/> gives what it would find there.</summary>
    public static void Limit(Func<string, string?> read, Action<string, string> set)
    {
        if (string.IsNullOrEmpty(read(Variable)) && string.IsNullOrEmpty(read(OldVariable)))
        {
            set(Variable, Size);
        }
    }
}
