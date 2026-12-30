using System.Text;

namespace MutateNet.Core.Tests;

public sealed class ResultCacheFileTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("mutate-cache-file-").FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private static Mutant M(int key, MutantStatus status = MutantStatus.Survived, string file = "a.cs") => Sample.Mutant(key, status, file: file, mutator: "m");

    private static TestCoverage T(string name, string? fingerprint) => new("uid-" + name, name, true, TimeSpan.Zero, [], fingerprint);

    private static ResultCache Parse(string json) => ResultCache.Parse(Encoding.UTF8.GetBytes(json));

    private static string Text(ResultCache cache, params Mutant[] mutants) => Encoding.UTF8.GetString(cache.Write(mutants));

    private static string Entry(int key, string status = "Survived", string tests = "\"A\"") =>
        $$"""{ "key": "{{key:x}}", "file": "a.cs", "mutator": "m", "status": "{{status}}", "tests": [{{tests}}] }""";

    private static bool Holds(ResultCache cache, int key, params TestCoverage[] covering) => cache.TryReuse(M(key), covering, out _, out _);

    [Fact]
    public void The_file_holds_the_sources_the_tests_and_the_verdicts_sorted()
    {
        string source = Directory.CreateDirectory(Path.Combine(_directory, "src")).FullName;
        File.WriteAllText(Path.Combine(source, "b.cs"), "b");
        File.WriteAllText(Path.Combine(source, "a.cs"), "a");
        ResultCache cache = ResultCache.Empty();
        Mutant killed = M(3, MutantStatus.Killed, "b.cs");
        (killed.KillingTest, killed.StatusReason) = ("B", "not needed for a kill");
        Mutant loop = M(2, MutantStatus.HitLimit, "b.cs");
        loop.StatusReason = MutantRunResult.HitLimitReason(9);
        Mutant survived = M(4), gone = M(1, file: "gone.cs");
        cache.Record(killed, [T("B", "fb"), T("A", "fa")]);
        cache.Record(gone, [T("A", "fa")]);
        cache.Record(loop, [T("A", "fa")]);
        cache.Record(survived, []);

        string text = Encoding.UTF8.GetString(cache.Write([killed, gone, loop, survived], source));

        Assert.Equal(
            $$"""
            {
              "version": 5,
              "files": {
                "a.cs": "{{ResultCache.HashText("a")}}",
                "b.cs": "{{ResultCache.HashText("b")}}"
              },
              "tests": {
                "A": "fa",
                "B": "fb"
              },
              "mutants": [
                {
                  "key": "00000000000000000000000000000004",
                  "file": "a.cs",
                  "mutator": "m",
                  "status": "Survived",
                  "tests": []
                },
                {
                  "key": "00000000000000000000000000000002",
                  "file": "b.cs",
                  "mutator": "m",
                  "status": "HitLimit",
                  "reason": "Hit limit reached: the mutant\u0027s code ran more than 9 times (likely an endless loop).",
                  "tests": [
                    "A"
                  ]
                },
                {
                  "key": "00000000000000000000000000000003",
                  "file": "b.cs",
                  "mutator": "m",
                  "status": "Killed",
                  "killedBy": "B",
                  "tests": [
                    "A",
                    "B"
                  ]
                },
                {
                  "key": "00000000000000000000000000000001",
                  "file": "gone.cs",
                  "mutator": "m",
                  "status": "Survived",
                  "tests": [
                    "A"
                  ]
                }
              ]
            }

            """.ReplaceLineEndings("\n"),
            text);
    }

    [Fact]
    public void Comments_and_trailing_commas_are_allowed_in_a_file_someone_edited() =>
        Assert.Equal(1, Parse($$"""{ "version": 5, /* mine */ "tests": { "A": "fa", }, "mutants": [ {{Entry(1)}}, ], }""").Count);

    [Theory]
    [InlineData("\"version\": 2,")]
    [InlineData("\"version\": 4,")]
    [InlineData("\"version\": \"3\",")]
    [InlineData("")]
    public void A_file_of_another_version_is_ignored(string version) =>
        Assert.Equal(0, Parse($$"""{ {{version}} "tests": { "A": "fa" }, "mutants": [ {{Entry(1)}} ] }""").Count);

    [Theory]
    [InlineData("")]
    [InlineData("\"files\": 5,")]
    public void Verdicts_are_read_without_the_hashes_of_the_files(string files) =>
        Assert.Equal(1, Parse($$"""{ "version": 5, {{files}} "tests": { "A": "fa" }, "mutants": [ {{Entry(1)}} ] }""").Count);

    [Theory]
    [InlineData("")]
    [InlineData("\"tests\": 5,")]
    public void Verdicts_without_tests_are_read_without_the_tests(string tests) =>
        Assert.Equal(1, Parse($$"""{ "version": 5, {{tests}} "mutants": [ {{Entry(1, tests: "")}} ] }""").Count);

    [Theory]
    [InlineData("")]
    [InlineData(", \"mutants\": 5")]
    public void Hashes_are_read_without_verdicts(string mutants)
    {
        ResultCache cache = Parse($$"""{ "version": 5, "files": { "a.cs": "old", "a.cs": "h", "b.cs": null }{{mutants}} }""");

        Assert.Equal(0, cache.Count);
        Assert.Equal(new Dictionary<string, string> { ["a.cs"] = "h", ["b.cs"] = "" }, cache.FileHashes);
    }

    [Fact]
    public void The_last_of_two_fingerprints_counts_and_a_missing_one_is_empty()
    {
        ResultCache cache = Parse($$"""{ "version": 5, "tests": { "A": "old", "A": "fa", "": null }, "mutants": [ {{Entry(1)}}, {{Entry(2, tests: "null")}} ] }""");

        Assert.True(Holds(cache, 1, T("A", "fa")));
        Assert.True(Holds(cache, 2, T("", "")));
    }

    [Theory]
    [InlineData("killed")]
    [InlineData("Nonsense")]
    [InlineData("Unconfirmed")]
    [InlineData("RuntimeError")]
    public void Entries_with_a_verdict_that_is_not_kept_are_skipped(string status)
    {
        ResultCache cache = Parse($$"""{ "version": 5, "tests": { "A": "fa" }, "mutants": [ {{Entry(1, status)}}, {{Entry(2)}} ] }""");

        Assert.Equal(1, cache.Count);
        Assert.True(Holds(cache, 2, T("A", "fa")));
    }

    [Fact]
    public void An_entry_of_an_unknown_test_is_skipped()
    {
        ResultCache cache = Parse($$"""{ "version": 5, "tests": { "A": "fa" }, "mutants": [ {{Entry(1, tests: "\"A\", \"gone\"")}}, {{Entry(2)}} ] }""");

        Assert.Equal(1, cache.Count);
        Assert.True(Holds(cache, 2, T("A", "fa")));
    }

    [Theory]
    [InlineData("")]
    [InlineData("\"file\": null, \"mutator\": null,")]
    public void The_file_and_the_mutator_of_an_entry_are_only_for_the_reader(string fields)
    {
        ResultCache cache = Parse($$"""{ "version": 5, "mutants": [ { "key": "1", {{fields}} "status": "Survived", "tests": [] } ] }""");

        Assert.Contains("      \"file\": \"\",\n      \"mutator\": \"\",\n", Text(cache, M(1)), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Saving_makes_the_folder_and_replaces_the_file_and_what_a_cancelled_run_left()
    {
        string folder = Path.Combine(_directory, "new", "folder"), path = Path.Combine(folder, "cache.json");
        ResultCache cache = ResultCache.Empty();
        cache.Record(M(1), []);
        cache.Record(M(2), []);

        await cache.SaveAsync(path, [M(1)], TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(path + ".tmp", "{ half a fi", TestContext.Current.CancellationToken);
        await cache.SaveAsync(path, [M(1), M(2)], TestContext.Current.CancellationToken);

        Assert.Equal([path], Directory.GetFiles(folder));
        Assert.Equal(2, (await ResultCache.LoadAsync(path, TestContext.Current.CancellationToken)).Count);
    }

    [Fact]
    public async Task Without_a_file_the_cache_is_empty()
    {
        Assert.Equal(0, (await ResultCache.LoadAsync(Path.Combine(_directory, "none.json"), TestContext.Current.CancellationToken)).Count);
        Assert.Equal(0, (await ResultCache.LoadAsync(_directory, TestContext.Current.CancellationToken)).Count);
    }

    [Fact]
    public void A_verdict_does_not_hold_for_fewer_tests_and_gives_nothing_then()
    {
        ResultCache cache = ResultCache.Empty();
        Mutant killed = M(1, MutantStatus.Killed);
        killed.KillingTest = "B";
        cache.Record(killed, [T("A", "fa"), T("B", "fb")]);

        Assert.False(cache.TryReuse(M(1), [T("A", "fa")], out MutantStatus status, out string? killer, out string? reason));

        Assert.Equal((MutantStatus.Pending, null, null), (status, killer, reason));
    }

    [Fact]
    public void A_later_verdict_replaces_the_earlier_one_and_one_that_is_not_kept_removes_it()
    {
        ResultCache cache = ResultCache.Empty();
        cache.Record(M(1), [T("A", "fa")]);
        cache.Record(M(1, MutantStatus.Killed), [T("A", "fa")]);
        Assert.True(cache.TryReuse(M(1), [T("A", "fa")], out MutantStatus status, out _));
        Assert.Equal(MutantStatus.Killed, status);

        cache.Record(M(1), [T("A", "fa"), T("B", null)]);
        Assert.Equal(0, cache.Count);
    }

    [Fact]
    public void An_entry_is_dropped_when_one_of_its_tests_has_changed()
    {
        ResultCache cache = Parse($$"""{ "version": 5, "tests": { "A": "fa", "B": "old" }, "mutants": [ {{Entry(1, tests: "\"A\", \"B\"")}}, {{Entry(2)}} ] }""");
        cache.Record(M(3), [T("B", "new")]);

        ResultCache saved = ResultCache.Parse(cache.Write([M(1), M(2), M(3)]));

        Assert.False(Holds(saved, 1, T("A", "fa"), T("B", "old")));
        Assert.True(Holds(saved, 2, T("A", "fa")));
        Assert.True(Holds(saved, 3, T("B", "new")));
    }

    // Tests of the same name in two projects can have different fingerprints, but the file has one for each name.
    [Theory]
    [InlineData(1, 2)]
    [InlineData(2, 1)]
    public void Of_new_verdicts_that_disagree_on_a_test_the_first_key_is_kept(int first, int second)
    {
        ResultCache cache = ResultCache.Empty();
        cache.Record(M(first), [T("A", "f" + first)]);
        cache.Record(M(second), [T("A", "f" + second)]);

        ResultCache saved = ResultCache.Parse(cache.Write([M(1), M(2)]));

        Assert.Equal(1, saved.Count);
        Assert.True(Holds(saved, 1, T("A", "f1")));
    }

    [Fact]
    public void A_reused_verdict_is_as_current_as_a_new_one()
    {
        ResultCache cache = Parse($$"""{ "version": 5, "tests": { "A": "f1" }, "mutants": [ {{Entry(1)}} ] }""");
        cache.Record(M(2), [T("A", "f2")]);
        Assert.True(Holds(cache, 1, T("A", "f1")));

        ResultCache saved = ResultCache.Parse(cache.Write([M(1), M(2)]));

        Assert.True(Holds(saved, 1, T("A", "f1")));
    }

    [Fact]
    public async Task Verdicts_can_be_recorded_reused_and_written_at_once()
    {
        // The scheduler records from as many threads as it runs mutants on.
        ResultCache cache = ResultCache.Empty();
        TestCoverage[] covering = [T("A", "fa")];
        Mutant[] mutants = [.. Enumerable.Range(1, 40).Select(i => M(i))];
        using var start = new Barrier(4);
        await Task.WhenAll(Enumerable.Range(0, 4).Select(worker => Task.Factory.StartNew(
            () =>
            {
                start.SignalAndWait(TestContext.Current.CancellationToken);
                foreach (Mutant mutant in mutants)
                {
                    cache.Record(mutant, covering);
                    cache.TryReuse(mutant, covering, out _, out _);
                    cache.Record(M(100 + worker, MutantStatus.Unconfirmed), covering);
                    cache.Write(mutants);
                }
            },
            TestContext.Current.CancellationToken,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default)));

        Assert.Equal(mutants.Length, cache.Count);
    }

    [Fact]
    public void A_file_has_changed_when_its_text_is_not_the_recorded_one_or_either_is_missing()
    {
        File.WriteAllText(Path.Combine(_directory, "same.cs"), "a\nb");
        File.WriteAllText(Path.Combine(_directory, "new.cs"), "a\nb");
        File.WriteAllText(Path.Combine(_directory, "joined.cs"), "ab");
        string hash = ResultCache.HashText("a\nb");
        ResultCache cache = Parse($$"""{ "version": 5, "files": { "same.cs": "{{hash}}", "deleted.cs": "{{hash}}", "joined.cs": "{{hash}}" } }""");

        Assert.Equal(["new.cs", "deleted.cs", "joined.cs"], cache.ChangedFiles(["new.cs", "same.cs", "deleted.cs", "joined.cs", "new.cs"], _directory));
    }

    [Fact]
    public void Missing_arguments_are_named()
    {
        ResultCache cache = ResultCache.Empty();

        Assert.Throws<ArgumentNullException>("mutants", () => cache.Write(null!));
        Assert.Throws<ArgumentNullException>("mutant", () => cache.TryReuse(null!, [], out _, out _));
        Assert.Throws<ArgumentNullException>("covering", () => cache.TryReuse(M(1), null!, out _, out _));
        Assert.Throws<ArgumentNullException>("mutant", () => cache.Record(null!, []));
        Assert.Throws<ArgumentNullException>("covering", () => cache.Record(M(1), null!));
        Assert.Throws<ArgumentNullException>("text", () => ResultCache.HashText(null!));
        Assert.Throws<ArgumentNullException>("relativePaths", () => cache.ChangedFiles(null!, _directory));
    }
}
