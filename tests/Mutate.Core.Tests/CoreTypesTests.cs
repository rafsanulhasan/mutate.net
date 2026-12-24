namespace MutateNet.Core.Tests;

public sealed class MutationLevelTests
{
    private static MutatorDescriptor D(string id, MutatorProfile profile = MutatorProfile.Default) => new(id, "group", "") { Profile = profile };

    [Theory]
    [InlineData("Basic", MutationLevel.Basic)]
    [InlineData("standard", MutationLevel.Standard)]
    [InlineData(" ADVANCED ", MutationLevel.Advanced)]
    [InlineData("complete", MutationLevel.Complete)]
    [InlineData("1", null)]
    [InlineData("Basic,Standard", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Levels_parse_by_name_only(string? text, MutationLevel? expected) => Assert.Equal(expected, MutationLevels.Parse(text));

    [Fact]
    public void Every_level_has_a_name() =>
        Assert.Equal(["Basic", "Standard", "Advanced", "Complete"], MutationLevels.Names);

    [Theory]
    [InlineData("arith.plus-to-minus", MutationLevel.Basic)]
    [InlineData("eq.eq-to-ne", MutationLevel.Basic)]
    [InlineData("rel.lt-to-le", MutationLevel.Basic)]
    [InlineData("logic.and-to-or", MutationLevel.Basic)]
    [InlineData("bit.and-to-or", MutationLevel.Basic)]
    [InlineData("pattern.negate", MutationLevel.Basic)]
    [InlineData("block.remove", MutationLevel.Basic)]
    [InlineData("null.coalesce-left", MutationLevel.Basic)]
    [InlineData("bool.true-to-false", MutationLevel.Standard)]
    [InlineData("initializer.object-to-empty", MutationLevel.Standard)]
    [InlineData("string.to-empty", MutationLevel.Standard)]
    [InlineData("string.empty-to-filled", MutationLevel.Standard)]
    [InlineData("string.empty-field-to-filled", MutationLevel.Standard)]
    [InlineData("string.interpolated-to-empty", MutationLevel.Standard)]
    [InlineData("string.isnullor-to-null-check", MutationLevel.Standard)]
    [InlineData("string.isnullorempty-to-empty-check", MutationLevel.Standard)]
    [InlineData("string.isnullorwhitespace-to-blank-check", MutationLevel.Standard)]
    [InlineData("string.isnullorwhitespace-to-isnullorempty", MutationLevel.Standard)]
    [InlineData("string.startswith-to-endswith", MutationLevel.Advanced)]
    [InlineData("math.max-to-min", MutationLevel.Advanced)]
    [InlineData("regex.anchor-removal", MutationLevel.Advanced)]
    [InlineData("initializer.collection-expression-to-empty", MutationLevel.Advanced)]
    [InlineData("initializer.empty-collection-expression-to-default", MutationLevel.Advanced)]
    // An IL mutator belongs where its source counterpart does.
    [InlineData("il.arith.add-to-sub", MutationLevel.Basic)]
    [InlineData("il.math.max-to-min", MutationLevel.Advanced)]
    [InlineData("il.string.to-empty", MutationLevel.Standard)]
    [InlineData("il.compare.lt-to-le", MutationLevel.Standard)]
    public void A_default_mutator_starts_at_the_level_Stryker_runs_it(string id, MutationLevel expected) =>
        Assert.Equal(expected, MutationLevels.Of(D(id)));

    [Fact]
    public void The_opt_in_profiles_start_at_the_higher_levels()
    {
        Assert.Equal(MutationLevel.Advanced, MutationLevels.Of(D("arith.x", MutatorProfile.Strong)));
        Assert.Equal(MutationLevel.Complete, MutationLevels.Of(D("arith.x", MutatorProfile.All)));
    }

    [Fact]
    public void A_descriptor_is_required() =>
        Assert.Equal("descriptor", Assert.Throws<ArgumentNullException>(() => MutationLevels.Of(null!)).ParamName);
}

public sealed class MutatorProfileTests
{
    [Theory]
    [InlineData("default", MutatorProfile.Default)]
    [InlineData("Standard", MutatorProfile.Default)]
    [InlineData(" strong ", MutatorProfile.Strong)]
    [InlineData("stronger", MutatorProfile.Strong)]
    [InlineData("ALL", MutatorProfile.All)]
    [InlineData("complete", MutatorProfile.All)]
    [InlineData("none", null)]
    [InlineData(null, null)]
    public void Profiles_parse_by_name(string? text, MutatorProfile? expected) => Assert.Equal(expected, MutatorProfiles.Parse(text));

    [Fact]
    public void Every_profile_has_a_name_that_parses_back()
    {
        MutatorProfile[] profiles = Enum.GetValues<MutatorProfile>();

        Assert.Equal(["default", "strong", "all"], MutatorProfiles.Names);
        Assert.Equal(MutatorProfiles.Names, profiles.Select(MutatorProfiles.Name));
        Assert.Equal(profiles, MutatorProfiles.Names.Select(n => MutatorProfiles.Parse(n)!.Value));
    }

    [Theory]
    [InlineData("*", "arith.plus-to-minus", true)]
    [InlineData("arith.*", "arith.plus-to-minus", true)]
    [InlineData("arith.*", "arithmetic.x", false)]
    [InlineData("arith.plus-to-minus", "arith.plus-to-minus", true)]
    [InlineData("arith.plus-to-minu", "arith.plus-to-minus", false)]
    [InlineData("arith", "arith.plus-to-minus", false)]
    [InlineData("Arith.*", "arith.plus-to-minus", false)]
    public void A_pattern_is_an_id_a_group_or_everything(string pattern, string id, bool expected) =>
        Assert.Equal(expected, MutatorProfiles.Matches(pattern, id));

    [Fact]
    public void A_mutator_runs_when_its_profile_or_level_is_within_the_filters()
    {
        var plain = new MutatorDescriptor("bool.x", "bool", ""); // default profile, Standard level
        MutatorDescriptor strong = plain with { Profile = MutatorProfile.Strong };

        Assert.True(MutatorProfiles.IsEnabled(plain, MutationFilter.All));
        Assert.False(MutatorProfiles.IsEnabled(strong, MutationFilter.All));
        Assert.True(MutatorProfiles.IsEnabled(strong, MutationFilter.All with { Profile = MutatorProfile.Strong }));
        Assert.True(MutatorProfiles.IsEnabled(strong, MutationFilter.All with { Profile = MutatorProfile.All }));
        Assert.True(MutatorProfiles.IsEnabled(strong, MutationFilter.All with { IncludeMutators = ["bool.*"] }));
        Assert.False(MutatorProfiles.IsEnabled(plain, MutationFilter.All with { ExcludeMutators = ["bool.x"] }));
        Assert.False(MutatorProfiles.IsEnabled(plain, MutationFilter.All with { Level = MutationLevel.Basic }));
        Assert.True(MutatorProfiles.IsEnabled(plain, MutationFilter.All with { Level = MutationLevel.Standard }));
        Assert.True(MutatorProfiles.IsEnabled(plain, MutationFilter.All with { Level = MutationLevel.Complete }));
    }

    [Fact]
    public void Arguments_are_required()
    {
        Assert.Equal("pattern", Assert.Throws<ArgumentNullException>(() => MutatorProfiles.Matches(null!, "a")).ParamName);
        Assert.Equal("mutatorId", Assert.Throws<ArgumentNullException>(() => MutatorProfiles.Matches("*", null!)).ParamName);
        Assert.Equal("descriptor", Assert.Throws<ArgumentNullException>(() => MutatorProfiles.IsEnabled(null!, MutationFilter.All)).ParamName);
        Assert.Equal("filter", Assert.Throws<ArgumentNullException>(() => MutatorProfiles.IsEnabled(new MutatorDescriptor("a", "a", ""), null!)).ParamName);
    }
}

public sealed class RunCompletionTests
{
    [Fact]
    public void A_run_is_complete_until_a_reason_is_given()
    {
        var completion = new RunCompletion();
        Assert.True(completion.IsComplete);
        Assert.Empty(completion.Reasons);

        completion.MarkIncomplete("time ran out");
        completion.MarkIncomplete("cancelled");
        completion.MarkIncomplete("time ran out");

        Assert.False(completion.IsComplete);
        Assert.Equal(["time ran out", "cancelled"], completion.Reasons);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public void A_reason_is_required(string reason)
    {
        var completion = new RunCompletion();
        Assert.Equal("reason", Assert.Throws<ArgumentException>(() => completion.MarkIncomplete(reason)).ParamName);
        Assert.True(completion.IsComplete);
    }

    [Fact]
    public void Reasons_given_at_the_same_time_are_all_kept()
    {
        var completion = new RunCompletion();
        string[] reasons = [.. Enumerable.Range(0, 200).Select(i => $"reason {i:000}")];
        using var together = new Barrier(4);

        Together.Run(4, thread =>
        {
            together.SignalAndWait();
            for (int i = thread; i < reasons.Length; i += 4)
            {
                completion.MarkIncomplete(reasons[i]);
            }
        });

        Assert.Equal(reasons, completion.Reasons.Order(StringComparer.Ordinal));
    }
}

/// <summary>Threads of their own, so that a busy thread pool cannot run them one after the other.</summary>
internal static class Together
{
    public static void Run(int threads, Action<int> work)
    {
        var errors = new System.Collections.Concurrent.ConcurrentQueue<Exception>();
        Thread[] all = [.. Enumerable.Range(0, threads).Select(i => new Thread(() =>
        {
            try
            {
                work(i);
            }
            catch (Exception ex)
            {
                errors.Enqueue(ex);
            }
        }))];
        foreach (Thread thread in all)
        {
            thread.Start();
        }

        foreach (Thread thread in all)
        {
            thread.Join();
        }

        Assert.Empty(errors);
    }
}

public sealed class RunTimingsTests
{
    private static TimeSpan Ms(double ms) => TimeSpan.FromMilliseconds(ms);

    [Fact]
    public void The_longest_occurrence_is_kept_whatever_the_order()
    {
        var timings = new RunTimings();
        timings.Add("a", Ms(500));
        timings.Add("a", Ms(300), count: 3);

        Assert.Equal(new TimingEntry("a", Ms(800), 4, Ms(500)), timings["a"]);
        Assert.Equal(Ms(200), timings["a"]!.Mean);
    }

    [Fact]
    public void A_note_changes_nothing_else_and_the_last_one_counts()
    {
        var timings = new RunTimings();
        timings.Add("copy", Ms(5));
        timings.Note("copy", "1 file");
        timings.Note("copy", "2 files");
        timings.Add("copy", Ms(5));

        Assert.Equal([new TimingEntry("copy", Ms(10), 2, Ms(5), "2 files")], timings.Entries);
    }

    [Fact]
    public void An_entry_that_never_happened_has_no_mean() =>
        Assert.Equal(TimeSpan.Zero, new TimingEntry("x", Ms(5), 0, TimeSpan.Zero).Mean);

    [Fact]
    public void The_breakdown_lines_up()
    {
        var timings = new RunTimings();
        timings.Add("host start", Ms(300));
        timings.Add("host start", Ms(500));
        timings.Add("build", Ms(1234.4));
        timings.Note("copy", "3 files");

        Assert.Equal(
            string.Concat(new[]
            {
                "> host start                 800 ms        2 x   mean   400 ms   max   500 ms",
                "> build                     1234 ms",
                "> copy                         0 ms   3 files",
            }.Select(line => line + Environment.NewLine)),
            timings.Format("> "));
        Assert.StartsWith("  host start ", timings.Format(), StringComparison.Ordinal);
    }

    [Fact]
    public void Threads_note_and_read_at_the_same_time()
    {
        var timings = new RunTimings();
        timings.Note("copy", "start");
        using var together = new Barrier(2);
        Together.Run(2, thread =>
        {
            for (int i = 0; i < 50; i++)
            {
                together.SignalAndWait();
                timings.Note("copy", $"{thread} {i}");
                together.SignalAndWait();
                Assert.EndsWith($" {i}", timings["copy"]!.Note, StringComparison.Ordinal);
            }
        });
    }

    [Fact]
    public void Times_added_at_the_same_time_all_count()
    {
        var timings = new RunTimings();
        using var together = new Barrier(2);
        Together.Run(2, _ =>
        {
            for (int i = 0; i < 50; i++)
            {
                together.SignalAndWait();
                timings.Add("request", Ms(1));
            }
        });

        Assert.Equal(new TimingEntry("request", Ms(100), 100, Ms(1)), timings["request"]);
    }

    [Fact]
    public void Names_and_entries_are_required()
    {
        var timings = new RunTimings();
        Assert.Equal("name", Assert.Throws<ArgumentException>(() => timings.Add("", TimeSpan.Zero)).ParamName);
        Assert.Equal("name", Assert.Throws<ArgumentException>(() => timings.Note("", "note")).ParamName);
        Assert.Equal("entries", Assert.Throws<ArgumentNullException>(() => RunTimings.Format(null!, "")).ParamName);
        Assert.Empty(timings.Entries);
    }
}

public sealed class DurationsTests
{
    [Fact]
    public void Max_is_the_longer_one()
    {
        TimeSpan one = TimeSpan.FromSeconds(1);
        TimeSpan two = TimeSpan.FromSeconds(2);
        Assert.Equal(two, Durations.Max(one, two));
        Assert.Equal(two, Durations.Max(two, one));
    }
}

public sealed class GlobEdgeTests
{
    [Theory]
    [InlineData("src/*", "src/a.cs", true)]
    [InlineData("src/*", "src/a/b.cs", false)]
    [InlineData("src/*.cs", "xsrc/a.cs", false)]
    [InlineData("src/*.cs", "src/a.csproj", false)]
    [InlineData("src/**/Calc.cs", "src/Calc.cs", true)]
    [InlineData("src/**/Calc.cs", "src/MyCalc.cs", false)]
    [InlineData("a**b", "a/x/b", true)]
    [InlineData("a**b", "a/x/c", false)]
    [InlineData("a?c", "a/c", false)]
    [InlineData("a.c", "abc", false)]
    [InlineData("./src/a.cs", "src/a.cs", true)]
    [InlineData("src/a.cs", "./src/a.cs", true)]
    [InlineData("src/./", "src/./", true)]
    public void Globs_match_the_whole_path(string pattern, string path, bool expected) =>
        Assert.Equal(expected, new Glob(pattern).IsMatch(path));

    [Fact]
    public void The_pattern_is_kept_as_given_and_required()
    {
        Assert.Equal(@".\src\*.cs", new Glob(@".\src\*.cs").Pattern);
        Assert.Equal("pattern", Assert.Throws<ArgumentNullException>(() => new Glob(null!)).ParamName);
        Assert.Equal("path", Assert.Throws<ArgumentNullException>(() => Glob.Normalize(null!)).ParamName);
    }
}

public sealed class DiskFullCodeTests
{
    private const int WindowsHandleDiskFull = unchecked((int)0x80070027);
    private const int WindowsDiskFull = unchecked((int)0x80070070);

    [Theory]
    [InlineData(WindowsHandleDiskFull, true, false, false)]
    [InlineData(WindowsDiskFull, true, false, false)]
    [InlineData(28, false, true, true)] // ENOSPC
    [InlineData(122, false, true, false)] // EDQUOT on Linux
    [InlineData(69, false, false, true)] // EDQUOT on macOS
    [InlineData(5, false, false, false)]
    public void Each_platform_has_its_own_codes_for_a_full_disk(int code, bool windows, bool linux, bool mac)
    {
        var error = new IOException("full", code);
        Assert.Equal(windows, DiskSpace.IsDiskFull(error, windows: true, mac: false));
        Assert.Equal(linux, DiskSpace.IsDiskFull(error, windows: false, mac: false));
        Assert.Equal(mac, DiskSpace.IsDiskFull(error, windows: false, mac: true));
    }

    [Fact]
    public void One_full_disk_among_several_errors_is_enough()
    {
        var full = new IOException("full", OperatingSystem.IsWindows() ? WindowsDiskFull : 28);
        var other = new IOException("other", 5);

        Assert.True(DiskSpace.IsDiskFull(new AggregateException(other, full)));
        Assert.False(DiskSpace.IsDiskFull(new AggregateException(other, new InvalidOperationException())));
        Assert.True(DiskSpace.IsDiskFull(new AggregateException(other, new IOException("full", WindowsDiskFull)), windows: true, mac: false));
        Assert.False(DiskSpace.IsDiskFull(new AggregateException(other, new IOException("full", 28)), windows: true, mac: false));
    }
}

public sealed class BuildContractTests
{
    [Fact]
    public void A_build_request_and_filter_mutate_everything_by_default()
    {
        var request = new MutationBuildRequest("a.csproj", "out", MutationFilter.All);

        Assert.Equal(1, request.FirstMutantId);
        Assert.Empty(request.ArchitectureTestApplications);
        Assert.Empty(request.Filter.IncludeFiles);
        Assert.Empty(request.Filter.ExcludeFiles);
        Assert.Empty(request.Filter.IncludeMutators);
        Assert.Empty(request.Filter.ExcludeMutators);
        Assert.Empty(request.Filter.DisabledEquivalentFilters);
        Assert.Equal(MutatorProfile.Default, request.Filter.Profile);
        Assert.Null(request.Filter.Level);
        Assert.False(request.Filter.KeepEquivalent);
    }

    [Fact]
    public void A_build_result_has_nothing_to_say_by_default()
    {
        var result = new MutationBuildResult { ProjectName = "a", ProjectPath = "a.csproj", Language = "csharp", Mutants = [], Timings = new PhaseTimings() };

        Assert.Empty(result.Errors);
        Assert.Empty(result.Warnings);
        Assert.Empty(result.SourceTexts);
        Assert.Empty(result.EquivalentMutants);
    }

    [Fact]
    public void A_mutator_is_on_by_default() =>
        Assert.Equal(MutatorProfile.Default, new MutatorDescriptor("a", "a", "").Profile);

    [Fact]
    public void The_use_between_two_samples_is_their_difference() =>
        Assert.Equal(
            new ResourceUse(7, TimeSpan.FromSeconds(2)),
            new ResourceUse(10, TimeSpan.FromSeconds(5)) - new ResourceUse(3, TimeSpan.FromSeconds(3)));

    [Fact]
    public void A_measured_phase_records_what_it_allocated()
    {
        var timings = new PhaseTimings();
        timings.Add("load", TimeSpan.FromMilliseconds(3));
        using (timings.Measure("generate"))
        {
            GC.KeepAlive(new byte[10_000_000]);
        }

        Assert.Equal(["load", "generate"], timings.Phases.Select(p => p.Key));
        Assert.Equal(TimeSpan.FromMilliseconds(3), timings.Phases[0].Value);
        Assert.Null(timings.Samples[0].Use);
        Assert.True(timings.Samples[1].Use!.Value.AllocatedBytes >= 5_000_000);
    }
}

public sealed class TestRunnerContractTests
{
    /// <summary>A runner that only implements what every runner must.</summary>
    private sealed class Minimal : ITestRunner
    {
        public List<bool> FreshHosts { get; } = [];

        public Task<CoverageResult> RunCoveragePassAsync(CancellationToken cancellationToken) => Task.FromResult(new CoverageResult([], []));

        public Task<MutantRunResult> RunMutantAsync(int mutantId, IReadOnlyList<string> testIds, TimeSpan timeout, bool freshHost, CancellationToken cancellationToken)
        {
            FreshHosts.Add(freshHost);
            return Task.FromResult(new MutantRunResult(MutantStatus.Survived, null, timeout));
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    [Fact]
    public async Task What_a_runner_leaves_out_has_a_default()
    {
        var minimal = new Minimal();
        ITestRunner runner = minimal;

        await runner.RunMutantAsync(1, [], TimeSpan.Zero, TestContext.Current.CancellationToken);
        await runner.RunMutantAsync(1, [], TimeSpan.Zero, freshHost: true, hitLimit: 5, TestContext.Current.CancellationToken);

        Assert.Equal([false, true], minimal.FreshHosts); // a warm host unless asked otherwise
        Assert.Empty(await runner.FindDoubtfulVerdictsAsync(TestContext.Current.CancellationToken));
        Assert.Empty(new CoverageResult([], []).ProcessStateMutantIds);
    }

    [Fact]
    public void Errors_and_reasons_say_what_happened()
    {
        Assert.Equal("The test filter matches none of the 42 tests found.", new NoTestsSelectedException(42).Message);
        string reason = MutantRunResult.HitLimitReason(1000);
        Assert.Equal("Hit limit reached: the mutant's code ran more than 1000 times (likely an endless loop).", reason);
        Assert.True(MutantRunResult.IsHitLimitReason(reason));
        Assert.False(MutantRunResult.IsHitLimitReason("Did not finish within 5000 ms."));
        Assert.False(MutantRunResult.IsHitLimitReason(null));
    }

    [Fact]
    public void Texts_of_the_same_length_give_different_keys() =>
        Assert.NotEqual(MutantKeyBuilder.Create().Append("abc").Build(), MutantKeyBuilder.Create().Append("abd").Build());
}
