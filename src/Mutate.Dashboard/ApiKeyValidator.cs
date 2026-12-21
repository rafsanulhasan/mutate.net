using System.Security.Cryptography;
using System.Text;

namespace MutateNet.Dashboard;

/// <summary>
/// Checks upload keys. Keys are kept only as SHA-256 hashes (configured as plain text or as <c>sha256:&lt;hex&gt;</c>)
/// and compared in constant time against every candidate.
/// </summary>
internal sealed class ApiKeyValidator
{
    private const string HashPrefix = "sha256:";
    private readonly List<byte[]> _global;
    private readonly Dictionary<string, List<byte[]>> _byProject = new(StringComparer.OrdinalIgnoreCase);

    public ApiKeyValidator(DashboardOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _global = [.. options.ApiKeys.Select(Parse)];
        foreach (ProjectApiKey key in options.ProjectApiKeys)
        {
            if (!_byProject.TryGetValue(key.Project, out List<byte[]>? keys))
            {
                _byProject[key.Project] = keys = [];
            }

            keys.Add(Parse(key.Key));
        }
    }

    /// <summary>True when at least one key is configured; without one, no upload is accepted.</summary>
    public bool HasKeys => _global.Count > 0 || _byProject.Count > 0;

    /// <summary>True when <paramref name="key"/> may upload reports for <paramref name="project"/>.</summary>
    public bool IsValid(string project, string? key)
    {
        if (string.IsNullOrEmpty(key))
        {
            return false;
        }

        byte[] hash = Hash(key);
        bool valid = false;
        foreach (byte[] candidate in _byProject.TryGetValue(project, out List<byte[]>? keys) ? _global.Concat(keys) : _global)
        {
            // No early exit: every candidate is compared, so the time does not tell which one matched.
            valid |= CryptographicOperations.FixedTimeEquals(hash, candidate);
        }

        return valid;
    }

    /// <summary>The <c>sha256:&lt;hex&gt;</c> form of a key, to put in configuration instead of the key itself.</summary>
    public static string HashForConfig(string key) => HashPrefix + Convert.ToHexStringLower(Hash(key));

    private static byte[] Hash(string key) => SHA256.HashData(Encoding.UTF8.GetBytes(key));

    private static byte[] Parse(string configured)
    {
        if (configured.StartsWith(HashPrefix, StringComparison.OrdinalIgnoreCase))
        {
            byte[] hash = Convert.FromHexString(configured.AsSpan(HashPrefix.Length).Trim());
            return hash.Length == SHA256.HashSizeInBytes
                ? hash
                : throw new InvalidOperationException($"A configured '{HashPrefix}' API key must be {SHA256.HashSizeInBytes * 2} hex digits.");
        }

        return Hash(configured);
    }
}
