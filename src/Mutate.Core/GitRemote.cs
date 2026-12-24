namespace MutateNet.Core;

/// <summary>Names a repository by its address.</summary>
public static class GitRemote
{
    /// <summary>
    /// A git remote as host/path, without scheme, user, port or .git: git@github.com:owner/repo.git and
    /// https://user@github.com/owner/repo both become github.com/owner/repo.
    /// </summary>
    public static string? Normalize(string remote)
    {
        ArgumentNullException.ThrowIfNull(remote);
        string value = remote.Trim();
        string? host;
        string path;
        if (!value.Contains("://", StringComparison.Ordinal) && value.IndexOf(':', StringComparison.Ordinal) is int colon and > 0)
        {
            // scp-like syntax: [user@]host:path
            string authority = value[..colon];
            host = authority[(authority.LastIndexOf('@') + 1)..];
            path = value[(colon + 1)..];
        }
        else if (Uri.TryCreate(value, UriKind.Absolute, out Uri? uri) && uri.Host.Length > 0)
        {
            host = uri.Host;
            path = Uri.UnescapeDataString(uri.AbsolutePath);
        }
        else
        {
            return null;
        }

        path = path.Trim('/');
        if (path.EndsWith(".git", StringComparison.OrdinalIgnoreCase))
        {
            path = path[..^4];
        }

        return path.Length == 0 ? null : $"{host}/{path}";
    }
}
