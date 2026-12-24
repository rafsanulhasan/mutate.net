using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;

namespace MutateNet.Dashboard;

/// <summary>
/// Checks the keys for uploading, administering and reading. Keys are kept only as SHA-256 hashes (configured as plain text or as <c>sha256:&lt;hex&gt;</c>)
/// and compared in constant time against every candidate.
/// </summary>
internal sealed class ApiKeyValidator
{
    private const string HashPrefix = "sha256:";
    private readonly List<byte[]> _global;
    private readonly List<byte[]> _admin;
    private readonly List<byte[]> _readers;
    private readonly ILookup<string, byte[]> _byProject;
    private readonly ConcurrentDictionary<string, string> _lent = new(StringComparer.Ordinal);

    public ApiKeyValidator(DashboardOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _global = [.. options.ApiKeys.Select(Parse)];
        _admin = options.AdminKeys.Count > 0 ? [.. options.AdminKeys.Select(Parse)] : _global;
        // Whoever may change everything may also read it. A project's key sees only its own uploads' answers.
        _readers = options.ReadKeys.Count > 0 ? [.. options.ReadKeys.Concat(options.AdminKeys).Concat(options.ApiKeys).Select(Parse)] : [];
        _byProject = options.ProjectApiKeys.ToLookup(key => key.Project, key => Parse(key.Key), StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>True when at least one key is configured; without one, no upload is accepted.</summary>
    public bool HasKeys => _global.Count > 0 || _byProject.Count > 0;

    /// <summary>True when someone can add projects.</summary>
    public bool HasAdminKeys => _admin.Count > 0;

    /// <summary>True when reading needs a key.</summary>
    public bool ReadingNeedsKey => _readers.Count > 0;

    /// <summary>True when <paramref name="key"/> may read a dashboard whose reading needs a key.</summary>
    public bool IsReader(string? key) => Matches(key, _readers);

    /// <summary>What a sign-in remembers of a key, so that it ends when the key is taken out of the settings.</summary>
    public static string Fingerprint(string key) => Convert.ToHexStringLower(Hash(key));

    /// <summary>True when <paramref name="fingerprint"/> is of a key that may read.</summary>
    public bool IsReaderFingerprint(string? fingerprint) => _readers.Any(r => Convert.ToHexStringLower(r) == fingerprint);

    /// <summary>
    /// True when <paramref name="key"/> may add, run and remove projects: an admin key, or without any configured, a key
    /// that may upload for every project.
    /// </summary>
    public bool IsAdmin(string? key) => Matches(key, _admin);

    /// <summary>Makes a key that may upload for one project until it is taken back, for a run that the dashboard starts.</summary>
    public string Lend(string project)
    {
        string key = RandomNumberGenerator.GetHexString(48, lowercase: true);
        _lent[key] = project;
        return key;
    }

    /// <summary>Ends a key from <see cref="Lend"/>.</summary>
    public void TakeBack(string key) => _lent.TryRemove(key, out _);

    /// <summary>True when <paramref name="key"/> may upload reports for <paramref name="project"/>.</summary>
    public bool IsValid(string project, string? key) =>
        Matches(key, _global.Concat(_byProject[project]).Concat(_lent.Where(l => l.Value == project).Select(l => Hash(l.Key))));

    private static bool Matches(string? key, IEnumerable<byte[]> candidates)
    {
        if (string.IsNullOrEmpty(key))
        {
            return false;
        }

        byte[] hash = Hash(key);
        bool valid = false;
        foreach (byte[] candidate in candidates)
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
