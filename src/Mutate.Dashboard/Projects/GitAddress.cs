namespace MutateNet.Dashboard;

/// <summary>Checks what people give as a repository's address and branch before git gets to see it.</summary>
internal static class GitAddress
{
    private const string Help = "Give the address that git clone takes: https://host/owner/repo.git, ssh://git@host/owner/repo.git or git@host:owner/repo.git.";

    /// <summary>What is wrong with an address, or null. Any host is fine; only HTTP(S) and SSH are.</summary>
    public static string? Problem(string address)
    {
        // "ext::command" and the like make git run a program, and a leading dash is an option.
        if (address.Length > 2048 || address.StartsWith('-') || address.Contains("::", StringComparison.Ordinal) || address.Any(c => char.IsControl(c) || char.IsWhiteSpace(c)))
        {
            return Help;
        }

        if (!address.Contains("://", StringComparison.Ordinal))
        {
            // user@host:path. One letter before the colon is a Windows drive.
            int colon = address.IndexOf(':', StringComparison.Ordinal);
            string host = colon == -1 ? "" : address[..colon];
            return host.Length > 1 && !host.Contains('/', StringComparison.Ordinal) && !host.Contains('\\', StringComparison.Ordinal) && !host.Contains("@-", StringComparison.Ordinal) && address.Length > colon + 1
                ? null
                : Help;
        }

        if (!Uri.TryCreate(address, UriKind.Absolute, out Uri? uri) || uri.Scheme is not ("https" or "http" or "ssh") || uri.Host.Length == 0 || uri.Host[0] == '-' || uri.AbsolutePath.Length < 2)
        {
            return Help;
        }

        // Everyone who can open the dashboard sees the address.
        return uri.UserInfo.Contains(':', StringComparison.Ordinal) || (uri.Scheme != "ssh" && uri.UserInfo.Length > 0)
            ? "Leave the user name, password or token out of the address: they go in the dashboard's settings, under Projects:GitCredentials."
            : null;
    }

    /// <summary>True for a name git accepts as a branch or tag.</summary>
    public static bool IsBranch(string name) =>
        name.Length is > 0 and <= 255 && name[0] is not ('-' or '/') && name[^1] is not ('/' or '.')
        && !name.Contains("..", StringComparison.Ordinal) && !name.Contains("//", StringComparison.Ordinal) && !name.Contains("@{", StringComparison.Ordinal)
        && !name.Any(c => char.IsControl(c) || " ~^:?*[\\".Contains(c, StringComparison.Ordinal));
}
