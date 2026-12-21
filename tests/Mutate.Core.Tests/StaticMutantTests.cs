using System.Collections.Concurrent;
using System.Text;

namespace MutateNet.Core.Tests;

/// <summary>Static mutants: code that runs once per process, found by a language module or by the coverage pass.</summary>
public sealed class StaticMutantTests
{
    private static Mutant M(int id, bool once = false, MutantStatus status = MutantStatus.Pending) => new()
    {
        RunsOncePerProcess = once,
        Id = id,
        Key = new MutantKey((ulong)id),
        MutatorId = "arith.plus-to-minus",
        Description = "+ to -",
        FilePath = "a.cs",
        Location = new SourceLocation(id, 1, id, 6, 0, 5),
        OriginalText = "a + b",
        ReplacementText = "a - b",
        Status = status,
    };

    private static TestCoverage T(string id, int ms, params int[] mutants) => new(id, id, Passed: true, TimeSpan.FromMilliseconds(ms), mutants);

    private sealed class Runner(CoverageResult coverage) : ITestRunner
    {
        public ConcurrentDictionary<int, (IReadOnlyList<string> Tests, bool FreshHost)> Calls { get; } = new();

        public Task<CoverageResult> RunCoveragePassAsync(CancellationToken cancellationToken) => Task.FromResult(coverage);

        public Task<MutantRunResult> RunMutantAsync(int mutantId, IReadOnlyList<string> testIds, TimeSpan timeout, bool freshHost, CancellationToken cancellationToken)
        {
            Calls[mutantId] = (testIds, freshHost);
            return Task.FromResult(new MutantRunResult(MutantStatus.Killed, testIds[0], TimeSpan.FromMilliseconds(250)));
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    [Fact]
    public async Task A_mutant_reached_only_outside_any_test_is_static_and_runs_every_test_in_a_fresh_host()
    {
        Mutant[] mutants = [M(1), M(2), M(3)];
        // 1: only at load time (static); 2: at load time and by test a (hybrid); 3: by test b only.
        var runner = new Runner(new CoverageResult([T("a", 10, 2), T("b", 20, 3)], StaticMutantIds: [1, 2]));

        SchedulerResult result = await MutantScheduler.RunAsync(mutants, runner, new SchedulerOptions(), null, TestContext.Current.CancellationToken);

        Assert.True(mutants[0].Static);
        Assert.False(mutants[1].Static);
        Assert.False(mutants[2].Static);
        Assert.Equal(["a", "b"], runner.Calls[1].Tests);
        Assert.True(runner.Calls[1].FreshHost);
        // A hybrid still runs every test in a fresh host: its load-time effect only shows there.
        Assert.Equal(["a", "b"], runner.Calls[2].Tests);
        Assert.True(runner.Calls[2].FreshHost);
        Assert.Equal(["b"], runner.Calls[3].Tests);
        Assert.False(runner.Calls[3].FreshHost);
        Assert.Equal(1, result.StaticTested);
        Assert.Equal(TimeSpan.FromMilliseconds(250), result.StaticTime);
        Assert.Equal(0, result.StaticIgnored);
    }

    [Fact]
    public async Task A_mutant_the_language_module_found_static_runs_every_test_in_a_fresh_host()
    {
        Mutant[] mutants = [M(1, once: true)];
        var runner = new Runner(new CoverageResult([T("a", 10, 1), T("b", 20)], []));

        await MutantScheduler.RunAsync(mutants, runner, new SchedulerOptions(), null, TestContext.Current.CancellationToken);

        Assert.True(mutants[0].Static);
        Assert.Equal(["a", "b"], runner.Calls[1].Tests);
        Assert.True(runner.Calls[1].FreshHost);
    }

    [Fact]
    public async Task Ignore_static_leaves_static_mutants_untested_and_out_of_the_score()
    {
        Mutant[] mutants = [M(1), M(2, once: true), M(3), M(4, once: true)];
        // 1: load time only; 2: static by analysis, reached by a; 3: ordinary; 4: static but reached by nothing.
        var runner = new Runner(new CoverageResult([T("a", 10, 2, 3)], StaticMutantIds: [1]));

        SchedulerResult result = await MutantScheduler.RunAsync(mutants, runner, new SchedulerOptions { IgnoreStatic = true }, null, TestContext.Current.CancellationToken);

        Assert.Equal([3], runner.Calls.Keys);
        Assert.All(mutants[..2], m =>
        {
            Assert.Equal(MutantStatus.Ignored, m.Status);
            Assert.Equal("static mutant (--ignore-static)", m.StatusReason);
        });
        Assert.Equal(MutantStatus.NoCoverage, mutants[3].Status);
        Assert.Equal(2, result.StaticIgnored);
        Assert.Equal(0, result.StaticTested);
        MutationScore score = MutationScore.From(mutants);
        // Killed 1 over killed 1 + no coverage 1: the ignored static mutants are not counted.
        Assert.Equal(50, score.Score);
    }

    [Fact]
    public async Task The_report_writes_static_only_for_static_mutants()
    {
        Mutant[] mutants = [M(1, once: true), M(2)];
        MutationReport report = MutationReport.Create("1.0.0", DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, [new MutationBuildResult
        {
            ProjectName = "Calc",
            ProjectPath = "/repo/Calc.csproj",
            Language = "csharp",
            Mutants = mutants,
            Timings = new PhaseTimings(),
        }]);
        using var stream = new MemoryStream();

        await report.WriteAsync(stream, TestContext.Current.CancellationToken);

        string json = Encoding.UTF8.GetString(stream.ToArray());
        Assert.Equal(1, CountOf(json, "\"static\": true"));
        Assert.DoesNotContain("\"static\": false", json, StringComparison.Ordinal);
        stream.Position = 0;
        MutationReport? read = await MutationReport.ReadAsync(stream, TestContext.Current.CancellationToken);
        Assert.Equal([true, false], read!.Projects[0].Files[0].Mutants.Select(m => m.Static));

        StrykerReport stryker = StrykerReport.Create(report, MutationThresholds.Default, (_, _) => null);
        Assert.Equal([true, null], stryker.Files.Values.Single().Mutants.Select(m => m.Static));
    }

    [Fact]
    public void The_summary_line_counts_static_mutants_tested_and_ignored()
    {
        Mutant tested = M(1, once: true, MutantStatus.Killed);
        tested.TestMilliseconds = 1500;
        Mutant ignored = M(2, once: true, MutantStatus.Ignored);
        ignored.StatusReason = SchedulerOptions.IgnoredStaticReason;

        Assert.Null(ReportFormats.StaticLine([M(3)]));
        Assert.Equal(
            "2 static mutants (code that runs once per process): 1 tested against every test, 1.5 s of test time, 1 ignored (--ignore-static)",
            ReportFormats.StaticLine([tested, ignored, M(3)]));
    }

    [Fact]
    public void Markdown_and_html_show_static_mutants()
    {
        Mutant survivor = M(1, once: true, MutantStatus.Survived);
        MutationReport report = MutationReport.Create("1.0.0", DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, [new MutationBuildResult
        {
            ProjectName = "Calc",
            ProjectPath = "/repo/Calc.csproj",
            Language = "csharp",
            Mutants = [survivor],
            Timings = new PhaseTimings(),
        }]);

        string markdown = ReportFormats.Markdown(report);
        string html = ReportFormats.Html(report, (_, _) => null);

        Assert.Contains("1 static mutant (code that runs once per process)", markdown, StringComparison.Ordinal);
        Assert.Contains("arith.plus-to-minus (static)", markdown, StringComparison.Ordinal);
        Assert.Contains("static (code that runs once per process)", html, StringComparison.Ordinal);
    }

    private static int CountOf(string text, string value)
    {
        int count = 0;
        for (int i = text.IndexOf(value, StringComparison.Ordinal); i >= 0; i = text.IndexOf(value, i + 1, StringComparison.Ordinal))
        {
            count++;
        }

        return count;
    }
}
