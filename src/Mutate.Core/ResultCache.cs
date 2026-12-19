using System.Text.Json;
using System.Text.Json.Serialization;

namespace MutateNet.Core;

/// <summary>
/// Verdicts from earlier runs, keyed by <see cref="MutantKey"/>. A verdict is reused only when the mutant's key
/// is unchanged (same member tokens, mutator and position), the same tests cover it, and every one of those
/// tests has the same source fingerprint. A test without a fingerprint makes the mutant run again.
/// </summary>
/// <remarks>
/// The key covers the mutated member only. A change elsewhere in the production code that alters what the
/// member does (a helper it calls, a constant it reads) is not seen; run without the cache to re-check all.
/// </remarks>
public sealed class ResultCache
{
    /// <summary>Bumped when the meaning of an entry changes; older files are ignored.</summary>
    public const int FormatVersion = 1;

    private readonly Dictionary<MutantKey, CacheEntry> _entries;

    private ResultCache(Dictionary<MutantKey, CacheEntry> entries) => _entries = entries;

    /// <summary>An empty cache.</summary>
    public static ResultCache Empty() => new([]);

    /// <summary>The number of entries.</summary>
    public int Count => _entries.Count;

    /// <summary>Loads a cache file; a missing, unreadable or older-format file gives an empty cache.</summary>
    public static async Task<ResultCache> LoadAsync(string path, CancellationToken cancellationToken)
    {
        if (!File.Exists(path))
        {
            return Empty();
        }

        try
        {
            await using FileStream stream = File.OpenRead(path);
            CacheFile? file = await JsonSerializer.DeserializeAsync(stream, CacheJsonContext.Default.CacheFile, cancellationToken).ConfigureAwait(false);
            if (file is null || file.Version != FormatVersion)
            {
                return Empty();
            }

            var entries = new Dictionary<MutantKey, CacheEntry>();
            foreach (CacheEntry entry in file.Entries)
            {
                entries[MutantKey.Parse(entry.Key)] = entry;
            }

            return new ResultCache(entries);
        }
        catch (Exception ex) when (ex is JsonException or IOException or FormatException or ArgumentException)
        {
            return Empty();
        }
    }

    /// <summary>
    /// Writes the cache, keeping only the keys of <paramref name="mutants"/>, so entries for deleted code go away.
    /// </summary>
    public async Task SaveAsync(string path, IEnumerable<Mutant> mutants, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(mutants);
        var keys = new HashSet<MutantKey>(mutants.Select(m => m.Key));
        var file = new CacheFile(FormatVersion, [.. _entries.Where(e => keys.Contains(e.Key)).Select(e => e.Value).OrderBy(e => e.Key, StringComparer.Ordinal)]);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        await using FileStream stream = File.Create(path);
        await JsonSerializer.SerializeAsync(stream, file, CacheJsonContext.Default.CacheFile, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Returns the earlier verdict for <paramref name="mutant"/> if it still holds for these covering tests.</summary>
    public bool TryReuse(Mutant mutant, IReadOnlyList<TestCoverage> covering, out MutantStatus status, out string? killingTest)
    {
        ArgumentNullException.ThrowIfNull(mutant);
        ArgumentNullException.ThrowIfNull(covering);
        status = MutantStatus.Pending;
        killingTest = null;
        if (!_entries.TryGetValue(mutant.Key, out CacheEntry? entry) || entry.Tests.Count != covering.Count)
        {
            return false;
        }

        var cached = entry.Tests.ToDictionary(t => t.Name, t => t.Fingerprint, StringComparer.Ordinal);
        foreach (TestCoverage test in covering)
        {
            if (test.Fingerprint is null || !cached.TryGetValue(test.DisplayName, out string? fingerprint) || fingerprint != test.Fingerprint)
            {
                return false;
            }
        }

        status = entry.Status;
        killingTest = entry.KillingTest;
        return true;
    }

    /// <summary>Records a fresh verdict. Only killed and survived verdicts are kept: timeouts and errors run again.</summary>
    public void Record(Mutant mutant, IReadOnlyList<TestCoverage> covering)
    {
        ArgumentNullException.ThrowIfNull(mutant);
        ArgumentNullException.ThrowIfNull(covering);
        if (mutant.Status is not (MutantStatus.Killed or MutantStatus.Survived) || covering.Any(t => t.Fingerprint is null))
        {
            lock (_entries)
            {
                _entries.Remove(mutant.Key);
            }

            return;
        }

        var entry = new CacheEntry(
            mutant.Key.ToString(),
            mutant.Status,
            mutant.KillingTest,
            [.. covering.Select(t => new CachedTest(t.DisplayName, t.Fingerprint)).OrderBy(t => t.Name, StringComparer.Ordinal)]);
        lock (_entries)
        {
            _entries[mutant.Key] = entry;
        }
    }

    internal sealed record CacheFile(int Version, IReadOnlyList<CacheEntry> Entries);

    internal sealed record CacheEntry(string Key, MutantStatus Status, string? KillingTest, IReadOnlyList<CachedTest> Tests);

    internal sealed record CachedTest(string Name, string? Fingerprint);
}

/// <summary>Source-generated JSON metadata for the result cache.</summary>
[JsonSourceGenerationOptions(
    WriteIndented = false,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    UseStringEnumConverter = true)]
[JsonSerializable(typeof(ResultCache.CacheFile))]
internal sealed partial class CacheJsonContext : JsonSerializerContext;
