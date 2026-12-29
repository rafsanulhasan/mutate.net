using System.IO.Hashing;
using System.Text;
using System.Text.Json;

namespace MutateNet.Core;

/// <summary>
/// Verdicts from earlier runs, keyed by <see cref="MutantKey"/>. A verdict is reused only when the mutant's key
/// is unchanged (same file, member, member tokens, mutator and position), the same tests cover it, and every one
/// of those tests has the same fingerprint, which stands for all that the test can reach. A test without a fingerprint makes the mutant run again.
/// </summary>
/// <remarks>
/// <para>
/// The same file format serves two purposes: the local result cache (<c>.mutate/mutate-cache.json</c>) and the
/// incremental file (<c>mutate-incremental.json</c>, <c>--incremental</c>) that is committed or kept in a CI cache.
/// The file is portable: it holds only project-relative paths with forward slashes, content hashes and test
/// names, no absolute paths, times or durations, and it is written with sorted keys, two-space indentation and
/// <c>\n</c> line endings, so an unchanged run writes the same bytes and a changed one gives a small diff.
/// </para>
/// <para>
/// The key covers the mutated member only. What else its verdict depends on (helpers, fixtures, packages, settings) is in the
/// fingerprints of the tests, which each test runner makes: see docs/incremental.md.
/// </para>
/// </remarks>
public sealed class ResultCache
{
    /// <summary>Bumped when the meaning of an entry changes; files with another version are ignored.</summary>
    public const int FormatVersion = 4;

    private readonly Dictionary<MutantKey, Entry> _entries;
    private readonly Lock _lock = new();

    private ResultCache(Dictionary<MutantKey, Entry> entries, IReadOnlyDictionary<string, string> fileHashes)
    {
        _entries = entries;
        FileHashes = fileHashes;
    }

    /// <summary>An empty cache.</summary>
    public static ResultCache Empty() => new([], new Dictionary<string, string>(StringComparer.Ordinal));

    /// <summary>The number of entries.</summary>
    public int Count => _entries.Count;

    /// <summary>
    /// The content hash of each mutated file when the cache was written (project-relative path to
    /// <see cref="HashText"/>), when the writer knew the sources. Informational: reuse is decided per mutant.
    /// </summary>
    public IReadOnlyDictionary<string, string> FileHashes { get; }

    /// <summary>The cache as it is now; later verdicts do not change it.</summary>
    public ResultCache Copy()
    {
        lock (_lock)
        {
            return new ResultCache(new Dictionary<MutantKey, Entry>(_entries), FileHashes);
        }
    }

    /// <summary>Loads a cache file; a missing, unreadable or other-version file gives an empty cache.</summary>
    public static async Task<ResultCache> LoadAsync(string path, CancellationToken cancellationToken)
    {
        await OffContext.Leave();
        if (!File.Exists(path))
        {
            return Empty();
        }

        try
        {
            return Parse(await File.ReadAllBytesAsync(path, cancellationToken));
        }
        catch (IOException)
        {
            return Empty();
        }
    }

    /// <summary>Reads the JSON form written by <see cref="Write"/>; anything else gives an empty cache.</summary>
    public static ResultCache Parse(ReadOnlySpan<byte> json)
    {
        try
        {
            var reader = new Utf8JsonReader(json, new JsonReaderOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            using JsonDocument document = JsonDocument.ParseValue(ref reader);
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("version", out JsonElement version)
                || version.ValueKind != JsonValueKind.Number
                || version.GetInt32() != FormatVersion)
            {
                return Empty();
            }

            var files = new Dictionary<string, string>(StringComparer.Ordinal);
            if (root.TryGetProperty("files", out JsonElement fileMap) && fileMap.ValueKind == JsonValueKind.Object)
            {
                foreach (JsonProperty file in fileMap.EnumerateObject())
                {
                    files[file.Name] = file.Value.GetString() ?? "";
                }
            }

            var tests = new Dictionary<string, string>(StringComparer.Ordinal);
            if (root.TryGetProperty("tests", out JsonElement testMap) && testMap.ValueKind == JsonValueKind.Object)
            {
                foreach (JsonProperty test in testMap.EnumerateObject())
                {
                    tests[test.Name] = test.Value.GetString() ?? "";
                }
            }

            var entries = new Dictionary<MutantKey, Entry>();
            if (root.TryGetProperty("mutants", out JsonElement mutants) && mutants.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement m in mutants.EnumerateArray())
                {
                    string? reason = m.TryGetProperty("reason", out JsonElement r) ? r.GetString() : null;
                    bool known = Enum.TryParse(m.GetProperty("status").GetString(), ignoreCase: false, out MutantStatus status);
                    if (status == MutantStatus.Timeout && MutantRunResult.IsHitLimitReason(reason))
                    {
                        // Written before a hit limit was an outcome of its own.
                        status = MutantStatus.HitLimit;
                    }

                    if (!known || !Cacheable(status))
                    {
                        continue;
                    }

                    string[] covering = [.. m.GetProperty("tests").EnumerateArray().Select(name => name.GetString() ?? "")];
                    if (!covering.All(tests.ContainsKey))
                    {
                        continue;
                    }

                    MutantKey key = MutantKey.Parse(m.GetProperty("key").GetString()!);
                    entries[key] = new Entry(
                        key,
                        m.TryGetProperty("file", out JsonElement f) ? f.GetString() ?? "" : "",
                        m.TryGetProperty("mutator", out JsonElement mutator) ? mutator.GetString() ?? "" : "",
                        status,
                        m.TryGetProperty("killedBy", out JsonElement killer) ? killer.GetString() : null,
                        [.. covering.Order(StringComparer.Ordinal).Select(name => new CachedTest(name, tests[name]))])
                    {
                        Reason = reason,
                    };
                }
            }

            return new ResultCache(entries, files);
        }
        catch (Exception ex) when (ex is JsonException or FormatException or ArgumentException or InvalidOperationException or KeyNotFoundException or OverflowException)
        {
            return Empty();
        }
    }

    /// <summary>
    /// Writes the cache, keeping only the keys of <paramref name="mutants"/>, so entries for deleted code go away.
    /// With <paramref name="sourceRoot"/> (the folder the mutants' paths are relative to) the content hash of each
    /// mutated file is recorded too.
    /// </summary>
    public async Task SaveAsync(string path, IEnumerable<Mutant> mutants, CancellationToken cancellationToken, string? sourceRoot = null)
    {
        await OffContext.Leave();
        byte[] bytes = Write(mutants, sourceRoot);
        string full = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        // Write beside it and move, so a cancelled run never leaves half a file for the next one (or a CI cache).
        string temporary = full + ".tmp";
        await File.WriteAllBytesAsync(temporary, bytes, cancellationToken);
        File.Move(temporary, full, overwrite: true);
    }

    /// <summary>The portable JSON form of the entries for <paramref name="mutants"/>; see <see cref="SaveAsync"/>.</summary>
    public byte[] Write(IEnumerable<Mutant> mutants, string? sourceRoot = null)
    {
        ArgumentNullException.ThrowIfNull(mutants);
        Mutant[] all = [.. mutants];
        var keys = new HashSet<MutantKey>(all.Select(KeyOf));
        Entry[] kept;
        lock (_lock)
        {
            kept = [.. _entries.Values.Where(e => keys.Contains(e.Key))];
        }

        // One fingerprint per test name. An entry kept from an earlier run (not tested or reused in this one) can
        // name a test whose fingerprint has changed since; such an entry could never be reused, so it is dropped (the
        // entries of this run come first).
        var tests = new SortedDictionary<string, string>(StringComparer.Ordinal);
        var dropped = new HashSet<MutantKey>();
        foreach (Entry entry in kept.OrderBy(e => !e.Fresh).ThenBy(e => e.Key.ToString(), StringComparer.Ordinal))
        {
            if (entry.Tests.Any(t => tests.TryGetValue(t.Name, out string? fingerprint) && fingerprint != t.Fingerprint))
            {
                dropped.Add(entry.Key);
            }
            else
            {
                foreach (CachedTest test in entry.Tests)
                {
                    tests.TryAdd(test.Name, test.Fingerprint);
                }
            }
        }

        var files = new SortedDictionary<string, string>(StringComparer.Ordinal);
        if (sourceRoot is not null)
        {
            foreach (string file in all.Select(m => m.FilePath).Distinct(StringComparer.Ordinal))
            {
                string full = Path.GetFullPath(Path.Combine(sourceRoot, file));
                if (File.Exists(full))
                {
                    files[Portable(file)] = HashText(File.ReadAllText(full));
                }
            }
        }

        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = true, NewLine = "\n" }))
        {
            writer.WriteStartObject();
            writer.WriteNumber("version", FormatVersion);
            writer.WriteStartObject("files");
            foreach ((string file, string hash) in files)
            {
                writer.WriteString(file, hash);
            }

            writer.WriteEndObject();
            writer.WriteStartObject("tests");
            foreach ((string name, string fingerprint) in tests)
            {
                writer.WriteString(name, fingerprint);
            }

            writer.WriteEndObject();
            writer.WriteStartArray("mutants");
            foreach (Entry entry in kept.Where(e => !dropped.Contains(e.Key)).OrderBy(e => Portable(e.File), StringComparer.Ordinal).ThenBy(e => e.Key.ToString(), StringComparer.Ordinal))
            {
                writer.WriteStartObject();
                writer.WriteString("key", entry.Key.ToString());
                writer.WriteString("file", Portable(entry.File));
                writer.WriteString("mutator", entry.Mutator);
                writer.WriteString("status", entry.Status.ToString());
                if (entry.KillingTest is not null)
                {
                    writer.WriteString("killedBy", entry.KillingTest);
                }

                if (entry.Reason is not null)
                {
                    writer.WriteString("reason", entry.Reason);
                }

                writer.WriteStartArray("tests");
                foreach (CachedTest test in entry.Tests)
                {
                    writer.WriteStringValue(test.Name);
                }

                writer.WriteEndArray();
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        buffer.WriteByte((byte)'\n');
        return buffer.ToArray();
    }

    /// <summary>Returns the earlier verdict for <paramref name="mutant"/> if it still holds for these covering tests.</summary>
    public bool TryReuse(Mutant mutant, IReadOnlyList<TestCoverage> covering, out MutantStatus status, out string? killingTest) =>
        TryReuse(mutant, covering, out status, out killingTest, out _);

    /// <summary>
    /// Returns the earlier verdict for <paramref name="mutant"/> if it still holds for these covering tests, with
    /// the status reason it had (set for a hit limit).
    /// </summary>
    public bool TryReuse(Mutant mutant, IReadOnlyList<TestCoverage> covering, out MutantStatus status, out string? killingTest, out string? reason)
    {
        ArgumentNullException.ThrowIfNull(mutant);
        ArgumentNullException.ThrowIfNull(covering);
        status = MutantStatus.Pending;
        killingTest = null;
        reason = null;
        Entry? entry;
        lock (_lock)
        {
            if (!_entries.TryGetValue(KeyOf(mutant), out entry))
            {
                return false;
            }
        }

        if (entry.Tests.Count != covering.Count)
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

        lock (_lock)
        {
            // Confirmed by this run's coverage: its test fingerprints are current.
            _entries[KeyOf(mutant)] = entry with { Fresh = true };
        }

        status = entry.Status;
        killingTest = entry.KillingTest;
        reason = entry.Reason;
        return true;
    }

    /// <summary>
    /// Records a fresh verdict. Kills, survivors and hit limits (an endless loop, found by counting, not by
    /// the clock) are kept; timeouts and runtime errors depend on the machine and run again.
    /// </summary>
    public void Record(Mutant mutant, IReadOnlyList<TestCoverage> covering)
    {
        ArgumentNullException.ThrowIfNull(mutant);
        ArgumentNullException.ThrowIfNull(covering);
        if (!Cacheable(mutant.Status) || covering.Any(t => t.Fingerprint is null))
        {
            lock (_lock)
            {
                _entries.Remove(KeyOf(mutant));
            }

            return;
        }

        var entry = new Entry(
            KeyOf(mutant),
            mutant.FilePath,
            mutant.MutatorId,
            mutant.Status,
            mutant.KillingTest,
            [.. covering.Select(t => new CachedTest(t.DisplayName, t.Fingerprint!)).DistinctBy(t => t.Name, StringComparer.Ordinal).OrderBy(t => t.Name, StringComparer.Ordinal)])
        {
            Reason = mutant.Status == MutantStatus.HitLimit ? mutant.StatusReason : null,
            Fresh = true,
        };
        lock (_lock)
        {
            _entries[KeyOf(mutant)] = entry;
        }
    }

    /// <summary>Drops a verdict that cannot be trusted, so that the next run tests the mutant.</summary>
    public void Forget(Mutant mutant)
    {
        ArgumentNullException.ThrowIfNull(mutant);
        lock (_lock)
        {
            _entries.Remove(KeyOf(mutant));
        }
    }

    /// <summary>
    /// A portable hash of a text file's content: XxHash128 of its UTF-8 text with line endings normalized to
    /// <c>\n</c>, so a checkout with CRLF endings hashes the same as one with LF.
    /// </summary>
    public static string HashText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return Convert.ToHexStringLower(XxHash128.Hash(Encoding.UTF8.GetBytes(text.ReplaceLineEndings("\n"))));
    }

    /// <summary>The files whose content differs from <see cref="FileHashes"/>, or that it does not list.</summary>
    public IReadOnlyList<string> ChangedFiles(IEnumerable<string> relativePaths, string sourceRoot)
    {
        ArgumentNullException.ThrowIfNull(relativePaths);
        var changed = new List<string>();
        foreach (string file in relativePaths.Distinct(StringComparer.Ordinal))
        {
            string full = Path.GetFullPath(Path.Combine(sourceRoot, file));
            if (!FileHashes.TryGetValue(Portable(file), out string? hash) || !File.Exists(full) || HashText(File.ReadAllText(full)) != hash)
            {
                changed.Add(file);
            }
        }

        return changed;
    }

    private static MutantKey KeyOf(Mutant mutant) => mutant.TargetFramework is { } framework
        ? MutantKeyBuilder.Create().Append(mutant.Key.ToString()).Append(framework).Build()
        : mutant.Key;

    private static string Portable(string path) => path.Replace('\\', '/');

    private static bool Cacheable(MutantStatus status) =>
        status is MutantStatus.Killed or MutantStatus.Survived or MutantStatus.HitLimit;

    private sealed record Entry(MutantKey Key, string File, string Mutator, MutantStatus Status, string? KillingTest, IReadOnlyList<CachedTest> Tests)
    {
        /// <summary>The status reason of a hit limit.</summary>
        public string? Reason { get; init; }

        /// <summary>Written or confirmed by this run, so its test fingerprints are current.</summary>
        public bool Fresh { get; init; }
    }

    private sealed record CachedTest(string Name, string Fingerprint);
}
