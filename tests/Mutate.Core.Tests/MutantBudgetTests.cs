using System.Collections.Concurrent;
using System.Text;

namespace MutateNet.Core.Tests;

public sealed class MutantBudgetTests
{
    private static Mutant M(int id, string file = "a.cs", string mutator = "arith.plus-to-minus") => new()
    {
        Id = id,
        Key = MutantKeyBuilder.Create().Append(file).Append(mutator).Append(id).Build(),
        MutatorId = mutator,
        Description = "x",
        FilePath = file,
        Location = default,
        OriginalText = "a",
        ReplacementText = "b",
    };

    private static TestCoverage T(string id, int ms, params int[] mutants) => new(id, id, Passed: true, TimeSpan.FromMilliseconds(ms), mutants, Fingerprint: "f-" + id, SourceFile: id + ".cs");

    /// <summary>Every mutant survives; each run moves the fake clock on by a second.</summary>
    private sealed class Runner(CoverageResult coverage, ManualClock? clock = null) : ITestRunner
    {
        public ConcurrentQueue<int> Runs { get; } = new();

        public Task<CoverageResult> RunCoveragePassAsync(CancellationToken cancellationToken) => Task.FromResult(coverage);

        public Task<MutantRunResult> RunMutantAsync(int mutantId, IReadOnlyList<string> testIds, TimeSpan timeout, bool freshHost, CancellationToken cancellationToken)
        {
            Runs.Enqueue(mutantId);
            clock?.Advance(TimeSpan.FromSeconds(1));
            return Task.FromResult(new MutantRunResult(MutantStatus.Survived, null, TimeSpan.FromMilliseconds(3)));
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class ManualClock : TimeProvider
    {
        private long _ticks;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => Interlocked.Read(ref _ticks);

        public void Advance(TimeSpan by) => Interlocked.Add(ref _ticks, by.Ticks);
    }

    /// <summary>Mutants 1..count, each covered by one test.</summary>
    private static (Mutant[] Mutants, CoverageResult Coverage) Covered(IEnumerable<Mutant> mutants)
    {
        Mutant[] all = [.. mutants];
        return (all, new CoverageResult([T("t", 10, [.. all.Select(m => m.Id)])], []));
    }

    [Fact]
    public async Task Max_mutants_tests_that_many_and_marks_the_rest_untested_outside_the_score()
    {
        (Mutant[] mutants, CoverageResult coverage) = Covered(Enumerable.Range(1, 10).Select(i => M(i)));
        var runner = new Runner(coverage);

        SchedulerResult result = await MutantScheduler.RunAsync(mutants, runner, new SchedulerOptions { MaxMutants = 4 }, null, TestContext.Current.CancellationToken);

        Assert.Equal(4, runner.Runs.Count);
        Assert.Equal((4, 6, true), (result.Tested, result.Untested, result.Incomplete));
        Assert.Contains("--max-mutants 4 left 6 untested", result.IncompleteReason, StringComparison.Ordinal);
        Mutant[] untested = [.. mutants.Where(m => !runner.Runs.Contains(m.Id))];
        Assert.All(untested, m => Assert.Equal(MutantStatus.Ignored, m.Status));
        Assert.All(untested, m => Assert.StartsWith(MutantBudget.ReasonPrefix, m.StatusReason, StringComparison.Ordinal));
        MutationScore score = MutationScore.From(mutants);
        Assert.Equal((4, 0, 6), (score.Survived, score.NoCoverage, score.Ignored));
        Assert.Equal(0, score.Score);
    }

    [Fact]
    public async Task A_budget_that_covers_every_mutant_leaves_the_run_complete()
    {
        (Mutant[] mutants, CoverageResult coverage) = Covered(Enumerable.Range(1, 3).Select(i => M(i)));

        SchedulerResult result = await MutantScheduler.RunAsync(mutants, new Runner(coverage), new SchedulerOptions { MaxMutants = 3, TimeBudget = TimeSpan.FromHours(1) }, null, TestContext.Current.CancellationToken);

        Assert.Equal((3, 0, false, null), (result.Tested, result.Untested, result.Incomplete, result.IncompleteReason));
        Assert.All(mutants, m => Assert.Equal(MutantStatus.Survived, m.Status));
    }

    [Fact]
    public void Spread_takes_one_mutant_per_file_before_a_second_from_any()
    {
        Mutant[] mutants = [.. new[] { "a.cs", "b.cs", "c.cs" }.SelectMany((file, f) => Enumerable.Range(1, 5).Select(i => M(f * 10 + i, file)))];

        List<Mutant> spread = MutantBudget.Spread(mutants, m => m);

        Assert.Equal(3, spread.Take(3).Select(m => m.FilePath).Distinct().Count());
        Assert.Equal(3, spread.Skip(3).Take(3).Select(m => m.FilePath).Distinct().Count());
        Assert.Equal(mutants.Length, spread.Distinct().Count());
    }

    [Fact]
    public void Spread_takes_each_mutator_group_of_a_file_in_turn()
    {
        Mutant[] mutants =
        [
            .. Enumerable.Range(1, 6).Select(i => M(i, mutator: "arith.plus-to-minus")),
            M(7, mutator: "equality.eq-to-ne"),
            M(8, mutator: "logical.and-to-or"),
        ];

        List<Mutant> spread = MutantBudget.Spread(mutants, m => m);

        Assert.Equal(["arith", "equality", "logical"], spread.Take(3).Select(m => MutantBudget.Group(m.MutatorId)).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task The_mutants_picked_are_the_same_in_every_run_whatever_the_input_order()
    {
        Mutant[] Make() => [.. new[] { "a.cs", "b.cs" }.SelectMany((file, f) => Enumerable.Range(1, 8).Select(i => M(f * 10 + i, file, i % 2 == 0 ? "arith.x" : "string.y")))];
        Mutant[] first = Make();
        Mutant[] second = [.. Make().Reverse()];
        var runner1 = new Runner(Covered(first).Coverage);
        var runner2 = new Runner(Covered(second).Coverage);

        await MutantScheduler.RunAsync(first, runner1, new SchedulerOptions { MaxMutants = 5 }, null, TestContext.Current.CancellationToken);
        await MutantScheduler.RunAsync(second, runner2, new SchedulerOptions { MaxMutants = 5 }, null, TestContext.Current.CancellationToken);

        Assert.Equal(runner1.Runs.Order(), runner2.Runs.Order());
    }

    [Fact]
    public async Task Reused_uncovered_and_out_of_scope_mutants_do_not_use_the_budget()
    {
        Mutant cached = M(1);
        Mutant uncovered = M(2);
        Mutant outOfScope = M(3, "old.cs");
        Mutant fresh = M(4);
        var cache = ResultCache.Empty();
        TestCoverage test = T("t", 10, 1, 3, 4);
        cached.Status = MutantStatus.Killed;
        cached.KillingTest = "t";
        cache.Record(cached, [test]);
        cached.Status = MutantStatus.Pending;
        var options = new SchedulerOptions { MaxMutants = 1, Cache = cache, InScope = (m, _) => m.FilePath == "a.cs", OutOfScopeReason = "unchanged" };

        SchedulerResult result = await MutantScheduler.RunAsync([cached, uncovered, outOfScope, fresh], new Runner(new CoverageResult([test], [])), options, null, TestContext.Current.CancellationToken);

        Assert.Equal((1, 1, 1, 0), (result.Tested, result.Reused, result.OutOfScope, result.Untested));
        Assert.Equal(
            [MutantStatus.Killed, MutantStatus.NoCoverage, MutantStatus.Ignored, MutantStatus.Survived],
            new[] { cached, uncovered, outOfScope, fresh }.Select(m => m.Status));
    }

    [Fact]
    public async Task Budget_skipped_mutants_are_not_cached_so_the_next_run_tests_them()
    {
        (Mutant[] mutants, CoverageResult coverage) = Covered(Enumerable.Range(1, 4).Select(i => M(i)));
        var cache = ResultCache.Empty();

        await MutantScheduler.RunAsync(mutants, new Runner(coverage), new SchedulerOptions { MaxMutants = 2, Cache = cache }, null, TestContext.Current.CancellationToken);

        Assert.Equal(2, mutants.Count(m => cache.TryReuse(m, coverage.Tests, out _, out _)));
    }

    [Fact]
    public async Task Time_budget_starts_no_mutant_once_it_is_used()
    {
        var clock = new ManualClock();
        (Mutant[] mutants, CoverageResult coverage) = Covered(Enumerable.Range(1, 10).Select(i => M(i, i % 2 == 0 ? "a.cs" : "b.cs")));
        var runner = new Runner(coverage, clock);
        var options = new SchedulerOptions { Concurrency = 1, TimeBudget = TimeSpan.FromSeconds(3), Clock = clock };

        SchedulerResult result = await MutantScheduler.RunAsync(mutants, runner, options, null, TestContext.Current.CancellationToken);

        Assert.Equal(3, runner.Runs.Count);
        Assert.Equal((3, 7, true), (result.Tested, result.Untested, result.Incomplete));
        Assert.Contains("--time-budget 3s ran out with 7 not started", result.IncompleteReason, StringComparison.Ordinal);
        Assert.Equal(7, mutants.Count(m => m.Status == MutantStatus.Ignored && m.StatusReason!.Contains("--time-budget", StringComparison.Ordinal)));
        // The ones that ran are spread over both files.
        Assert.Equal(2, mutants.Where(m => runner.Runs.Contains(m.Id)).Select(m => m.FilePath).Distinct().Count());
    }

    [Fact]
    public async Task Both_budgets_add_up_in_the_reason()
    {
        var clock = new ManualClock();
        (Mutant[] mutants, CoverageResult coverage) = Covered(Enumerable.Range(1, 10).Select(i => M(i)));
        var options = new SchedulerOptions { Concurrency = 1, MaxMutants = 5, TimeBudget = TimeSpan.FromSeconds(2), Clock = clock };

        SchedulerResult result = await MutantScheduler.RunAsync(mutants, new Runner(coverage, clock), options, null, TestContext.Current.CancellationToken);

        Assert.Equal((2, 8), (result.Tested, result.Untested));
        Assert.Equal("--max-mutants 5 left 5 untested; --time-budget 2s ran out with 3 not started (8 of 10 mutants that needed a test run).", result.IncompleteReason);
    }

    [Fact]
    public async Task The_report_says_the_run_is_incomplete()
    {
        (Mutant[] mutants, CoverageResult coverage) = Covered(Enumerable.Range(1, 5).Select(i => M(i)));
        SchedulerResult testing = await MutantScheduler.RunAsync(mutants, new Runner(coverage), new SchedulerOptions { MaxMutants = 2 }, null, TestContext.Current.CancellationToken);
        var build = new MutationBuildResult { ProjectName = "p", ProjectPath = "p.csproj", Language = "csharp", Mutants = mutants, Timings = new PhaseTimings() };

        MutationReport report = MutationReport.Create("1.0.0", DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, [build], testing: testing);
        using var stream = new MemoryStream();
        await report.WriteAsync(stream, TestContext.Current.CancellationToken);
        string json = Encoding.UTF8.GetString(stream.ToArray());

        Assert.Contains("\"incomplete\": true", json, StringComparison.Ordinal);
        Assert.Contains("\"untested\": 3", json, StringComparison.Ordinal);
        Assert.Contains("\"incompleteReason\": \"--max-mutants 2 left 3 untested", json, StringComparison.Ordinal);
        Assert.Contains("Incomplete run:", ReportFormats.Markdown(report), StringComparison.Ordinal);
        MutationReport complete = MutationReport.Create("1.0.0", DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, [build]);
        Assert.False(complete.Incomplete);
        Assert.Null(complete.Untested);
    }

    [Theory]
    [InlineData("90s", 90_000)]
    [InlineData("5m", 300_000)]
    [InlineData("1h30m", 5_400_000)]
    [InlineData("2m30s", 150_000)]
    [InlineData("1h2m3s", 3_723_000)]
    [InlineData("1.5h", 5_400_000)]
    [InlineData("500ms", 500)]
    [InlineData("300", 300_000)]
    [InlineData("2.5", 2_500)]
    [InlineData("1.007", 1_007)] // a little less in binary
    [InlineData(" 10M ", 600_000)]
    [InlineData("00:05:00", 300_000)]
    [InlineData("1:30:00", 5_400_000)]
    public void Durations_parse(string text, int milliseconds)
    {
        Assert.True(MutantBudget.TryParseDuration(text, out TimeSpan duration));
        Assert.Equal(TimeSpan.FromMilliseconds(milliseconds), duration);
    }

    [Theory]
    [InlineData("")]
    [InlineData("0")]
    [InlineData("0s")]
    [InlineData("-5m")]
    [InlineData("5x")]
    [InlineData("m")]
    [InlineData("30m1h")]
    [InlineData("5m5m")]
    [InlineData("five minutes")]
    public void Bad_durations_do_not_parse(string text) =>
        Assert.False(MutantBudget.TryParseDuration(text, out _));

    [Theory]
    [InlineData(90_000, "1m30s")]
    [InlineData(5_400_000, "1h30m")]
    [InlineData(300_000, "5m")]
    [InlineData(1_500, "1.5s")]
    [InlineData(90_000_000, "25h")]
    public void Durations_format_the_way_they_parse(int milliseconds, string text)
    {
        Assert.Equal(text, MutantBudget.FormatDuration(TimeSpan.FromMilliseconds(milliseconds)));
        Assert.True(MutantBudget.TryParseDuration(text, out TimeSpan back));
        Assert.Equal(TimeSpan.FromMilliseconds(milliseconds), back);
    }
}
