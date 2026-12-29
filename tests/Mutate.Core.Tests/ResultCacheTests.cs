namespace MutateNet.Core.Tests;

public sealed class ResultCacheTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("mutate-cache-").FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private static Mutant M(int id, ulong key, MutantStatus status = MutantStatus.Pending) => new()
    {
        Id = id,
        Key = new MutantKey(key),
        MutatorId = "arith.plus-to-minus",
        Description = "+ to -",
        FilePath = "a.cs",
        Location = default,
        OriginalText = "a + b",
        ReplacementText = "a - b",
        Status = status,
    };

    private static TestCoverage T(string name, string? fingerprint, params int[] mutants) =>
        new("uid-" + name, name, true, TimeSpan.FromMilliseconds(5), mutants, fingerprint);

    private async Task<ResultCache> RoundTripAsync(ResultCache cache, params Mutant[] mutants)
    {
        string path = Path.Combine(_directory, "cache.json");
        await cache.SaveAsync(path, mutants, TestContext.Current.CancellationToken);
        return await ResultCache.LoadAsync(path, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task A_verdict_is_reused_while_the_mutant_and_its_tests_are_unchanged()
    {
        ResultCache cache = ResultCache.Empty();
        Mutant killed = M(1, 10, MutantStatus.Killed);
        killed.KillingTest = "A";
        cache.Record(killed, [T("A", "fa", 1), T("B", "fb", 1)]);

        ResultCache loaded = await RoundTripAsync(cache, killed);

        Assert.True(loaded.TryReuse(M(7, 10), [T("B", "fb"), T("A", "fa")], out MutantStatus status, out string? killer));
        Assert.Equal((MutantStatus.Killed, "A"), (status, killer));
    }

    [Fact]
    public async Task A_verdict_that_was_forgotten_is_not_reused()
    {
        ResultCache cache = ResultCache.Empty();
        Mutant first = M(1, 10, MutantStatus.Killed), second = M(2, 11, MutantStatus.Survived);
        first.KillingTest = "A";
        cache.Record(first, [T("A", "fa", 1)]);
        cache.Record(second, [T("A", "fa", 1)]);

        cache.Forget(first);
        ResultCache loaded = await RoundTripAsync(cache, first, second);

        Assert.Multiple(
            () => loaded.TryReuse(M(1, 10), [T("A", "fa")], out _, out _).ShouldBeFalse(),
            () => loaded.TryReuse(M(2, 11), [T("A", "fa")], out _, out _).ShouldBeTrue(),
            () => Should.NotThrow(() => cache.Forget(first)),
            () => Should.Throw<ArgumentNullException>(() => cache.Forget(null!)));
    }

    [Theory]
    [InlineData("A", "changed")]
    [InlineData("C", "fa")]
    public async Task A_changed_or_different_covering_test_runs_the_mutant_again(string name, string fingerprint)
    {
        ResultCache cache = ResultCache.Empty();
        Mutant survived = M(1, 10, MutantStatus.Survived);
        cache.Record(survived, [T("A", "fa", 1)]);
        ResultCache loaded = await RoundTripAsync(cache, survived);

        Assert.False(loaded.TryReuse(M(1, 10), [T(name, fingerprint)], out _, out _));
        Assert.False(loaded.TryReuse(M(1, 10), [T("A", "fa"), T("B", "fb")], out _, out _));
        Assert.False(loaded.TryReuse(M(1, 11), [T("A", "fa")], out _, out _));
    }

    [Fact]
    public async Task Each_target_framework_has_a_verdict_of_its_own()
    {
        ResultCache cache = ResultCache.Empty();
        Mutant older = M(1, 10, MutantStatus.Survived);
        Mutant newer = M(2, 10, MutantStatus.Killed);
        (older.TargetFramework, newer.TargetFramework) = ("net10.0", "net11.0");
        cache.Record(older, [T("A", "fa")]);
        cache.Record(newer, [T("A", "fa")]);

        ResultCache loaded = await RoundTripAsync(cache, older, newer);

        Assert.True(loaded.TryReuse(older, [T("A", "fa")], out MutantStatus first, out _));
        Assert.True(loaded.TryReuse(newer, [T("A", "fa")], out MutantStatus second, out _));
        Assert.Equal((MutantStatus.Survived, MutantStatus.Killed), (first, second));
        Assert.False(loaded.TryReuse(M(3, 10), [T("A", "fa")], out _, out _));
    }

    [Fact]
    public async Task Only_killed_and_survived_verdicts_with_fingerprinted_tests_are_kept()
    {
        ResultCache cache = ResultCache.Empty();
        Mutant timeout = M(1, 10, MutantStatus.Timeout);
        Mutant unknownTest = M(2, 20, MutantStatus.Survived);
        cache.Record(timeout, [T("A", "fa")]);
        cache.Record(unknownTest, [T("A", null)]);

        ResultCache loaded = await RoundTripAsync(cache, timeout, unknownTest);

        Assert.Equal(0, loaded.Count);
    }

    [Fact]
    public async Task Entries_for_mutants_that_no_longer_exist_are_dropped_and_bad_files_are_ignored()
    {
        ResultCache cache = ResultCache.Empty();
        cache.Record(M(1, 10, MutantStatus.Survived), [T("A", "fa")]);
        cache.Record(M(2, 20, MutantStatus.Survived), [T("A", "fa")]);

        ResultCache loaded = await RoundTripAsync(cache, M(2, 20));
        await File.WriteAllTextAsync(Path.Combine(_directory, "bad.json"), "{ not json", TestContext.Current.CancellationToken);
        ResultCache bad = await ResultCache.LoadAsync(Path.Combine(_directory, "bad.json"), TestContext.Current.CancellationToken);

        Assert.Equal(1, loaded.Count);
        Assert.Equal(0, bad.Count);
    }

    [Fact]
    public async Task A_cache_that_another_program_holds_is_empty()
    {
        string path = Path.Combine(_directory, "held.json");
        using var held = new FileStream(path, FileMode.Create, FileAccess.ReadWrite, FileShare.None);

        (await ResultCache.LoadAsync(path, TestContext.Current.CancellationToken)).Count.ShouldBe(0);
    }

    private static Mutant At(int id, ulong key, string file, MutantStatus status = MutantStatus.Pending)
    {
        Mutant mutant = M(id, key, status);
        return new Mutant
        {
            Id = mutant.Id,
            Key = mutant.Key,
            MutatorId = mutant.MutatorId,
            Description = mutant.Description,
            FilePath = file,
            Location = mutant.Location,
            OriginalText = mutant.OriginalText,
            ReplacementText = mutant.ReplacementText,
            Status = status,
        };
    }

    [Fact]
    public void The_file_is_portable_stable_and_sorted()
    {
        string source = Path.Combine(_directory, "src");
        Directory.CreateDirectory(Path.Combine(source, "sub"));
        File.WriteAllText(Path.Combine(source, "sub", "b.cs"), "class B {}\r\n");
        File.WriteAllText(Path.Combine(source, "a.cs"), "class A {}\n");
        ResultCache cache = ResultCache.Empty();
        Mutant first = At(2, 20, "sub/b.cs", MutantStatus.Killed);
        first.KillingTest = "Z";
        Mutant second = At(1, 10, "a.cs", MutantStatus.Survived);
        cache.Record(first, [T("Z", "fz"), T("A", "fa")]);
        cache.Record(second, [T("A", "fa")]);

        byte[] bytes = cache.Write([first, second], source);
        string text = System.Text.Encoding.UTF8.GetString(bytes);
        byte[] again = ResultCache.Parse(bytes).Write([second, first], source);

        Assert.Equal(bytes, again);
        Assert.DoesNotContain(_directory, text, StringComparison.Ordinal);
        Assert.DoesNotContain("\r", text, StringComparison.Ordinal);
        Assert.EndsWith("}\n", text, StringComparison.Ordinal);
        Assert.True(text.IndexOf("\"a.cs\"", StringComparison.Ordinal) < text.IndexOf("\"sub/b.cs\"", StringComparison.Ordinal));
        Assert.True(text.IndexOf("\"key\": \"" + new MutantKey(10), StringComparison.Ordinal) < text.IndexOf("\"key\": \"" + new MutantKey(20), StringComparison.Ordinal));
        Assert.Contains("\"killedBy\": \"Z\"", text, StringComparison.Ordinal);
        Assert.Contains("\"Z\": \"fz\"", text, StringComparison.Ordinal);
        Assert.Equal(ResultCache.HashText("class B {}\n"), ResultCache.Parse(bytes).FileHashes["sub/b.cs"]);
    }

    [Fact]
    public void Line_endings_do_not_change_a_file_hash_and_changed_files_are_found()
    {
        string source = Path.Combine(_directory, "src");
        Directory.CreateDirectory(source);
        File.WriteAllText(Path.Combine(source, "a.cs"), "a\r\nb\r\n");
        File.WriteAllText(Path.Combine(source, "b.cs"), "b");
        ResultCache cache = ResultCache.Empty();
        Mutant a = At(1, 10, "a.cs", MutantStatus.Survived);
        Mutant b = At(2, 20, "b.cs", MutantStatus.Survived);
        cache.Record(a, [T("A", "fa")]);
        ResultCache loaded = ResultCache.Parse(cache.Write([a, b], source));

        File.WriteAllText(Path.Combine(source, "a.cs"), "a\nb\n");
        File.WriteAllText(Path.Combine(source, "b.cs"), "changed");

        Assert.Equal(ResultCache.HashText("x\r\ny"), ResultCache.HashText("x\ny"));
        Assert.Equal(["b.cs"], loaded.ChangedFiles(["a.cs", "b.cs"], source));
    }

    [Fact]
    public void Hit_limits_are_kept_with_their_reason_but_timeouts_are_not()
    {
        ResultCache cache = ResultCache.Empty();
        Mutant loop = M(1, 10, MutantStatus.HitLimit);
        loop.StatusReason = MutantRunResult.HitLimitReason(1000);
        Mutant slow = M(2, 20, MutantStatus.Timeout);
        slow.StatusReason = "Did not finish within 5000 ms.";
        cache.Record(loop, [T("A", "fa")]);
        cache.Record(slow, [T("A", "fa")]);

        ResultCache loaded = ResultCache.Parse(cache.Write([loop, slow]));

        Assert.Equal(1, loaded.Count);
        Assert.True(loaded.TryReuse(M(5, 10), [T("A", "fa")], out MutantStatus status, out _, out string? reason));
        Assert.Equal(MutantStatus.HitLimit, status);
        Assert.Equal(loop.StatusReason, reason);
    }

    [Fact]
    public void A_hit_limit_saved_as_a_timeout_by_an_older_version_is_read_as_a_hit_limit()
    {
        ResultCache cache = ResultCache.Empty();
        Mutant loop = M(1, 10, MutantStatus.HitLimit);
        loop.StatusReason = MutantRunResult.HitLimitReason(1000);
        cache.Record(loop, [T("A", "fa")]);
        string written = System.Text.Encoding.UTF8.GetString(cache.Write([loop]));
        Assert.Contains("\"HitLimit\"", written, StringComparison.Ordinal);

        ResultCache loaded = ResultCache.Parse(System.Text.Encoding.UTF8.GetBytes(written.Replace("\"HitLimit\"", "\"Timeout\"", StringComparison.Ordinal)));

        Assert.True(loaded.TryReuse(M(5, 10), [T("A", "fa")], out MutantStatus status, out _, out _));
        Assert.Equal(MutantStatus.HitLimit, status);
    }

    [Fact]
    public void An_older_entry_whose_test_has_since_changed_is_dropped_on_save()
    {
        ResultCache cache = ResultCache.Empty();
        Mutant old = M(1, 10, MutantStatus.Survived);
        cache.Record(old, [T("A", "old")]);
        ResultCache loaded = ResultCache.Parse(cache.Write([old]));

        // A later run (say with --since) leaves mutant 10 out but retests mutant 20 under the changed test A.
        Mutant fresh = M(2, 20, MutantStatus.Killed);
        loaded.Record(fresh, [T("A", "new")]);
        ResultCache saved = ResultCache.Parse(loaded.Write([M(1, 10), fresh]));

        Assert.Equal(1, saved.Count);
        Assert.False(saved.TryReuse(M(1, 10), [T("A", "new")], out _, out _));
        Assert.True(saved.TryReuse(M(2, 20), [T("A", "new")], out _, out _));
    }

    [Fact]
    public void A_reused_verdict_is_written_again()
    {
        ResultCache cache = ResultCache.Empty();
        Mutant survived = M(1, 10, MutantStatus.Survived);
        cache.Record(survived, [T("A", "fa")]);
        ResultCache loaded = ResultCache.Parse(cache.Write([survived]));

        Assert.True(loaded.TryReuse(M(1, 10), [T("A", "fa")], out _, out _));

        Assert.Equal(1, ResultCache.Parse(loaded.Write([M(1, 10)])).Count);
    }

    [Theory]
    [InlineData("""{ "version": 1, "entries": [] }""")]
    [InlineData("""{ "version": 4, "tests": {}, "mutants": [ { "key": "0a", "status": "Survived", "tests": ["missing"] } ] }""")]
    [InlineData("""[]""")]
    [InlineData("""{ "version": 4, "mutants": [ { "key": "zz", "status": "Killed", "tests": [] } ] }""")]
    public void Old_or_damaged_files_and_entries_give_nothing(string json)
    {
        Assert.Equal(0, ResultCache.Parse(System.Text.Encoding.UTF8.GetBytes(json)).Count);
    }
}
