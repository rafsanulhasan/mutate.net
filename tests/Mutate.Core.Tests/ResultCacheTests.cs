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
}
