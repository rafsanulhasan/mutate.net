namespace MutateNet.Core.Tests;

/// <summary>Counts that go from one shape to another, and sums over several runs.</summary>
public sealed class CountsTests
{
    [Fact]
    public void Live_counts_and_a_score_hold_the_same_numbers()
    {
        var counts = new LiveCounts(1, 2, 3, 4, 5, 6, 7, 8, 9);

        MutationScore score = counts.ToScore();

        Assert.Equal((1, 2, 3, 4, 5, 6, 7, 8, 9), (score.Killed, score.Survived, score.Timeout, score.HitLimit, score.NoCoverage, score.CompileError, score.RuntimeError, score.Ignored, score.Pending));
        Assert.Equal(counts, LiveCounts.From(score));
    }

    [Fact]
    public void Everything_several_test_phases_measured_adds_up()
    {
        SchedulerResult Result(int n, string? reason) => new(n, default, default, n)
        {
            StaticTested = n,
            StaticTime = TimeSpan.FromSeconds(n),
            StaticIgnored = n,
            RetestedKills = n,
            UnconfirmedKills = n,
            UncheckedKills = n,
            ConfirmTime = TimeSpan.FromSeconds(n),
            Untested = reason is null ? 0 : n,
            IncompleteReason = reason,
        };

        SchedulerResult all = SchedulerResult.Combine([Result(1, "Out of time."), Result(2, "Too many."), Result(4, "Out of time.")])!;

        Assert.Equal((7, 7, 7, 7, 7, 7), (all.StaticTested, all.StaticIgnored, all.RetestedKills, all.UnconfirmedKills, all.UncheckedKills, all.Untested));
        Assert.Equal((TimeSpan.FromSeconds(7), TimeSpan.FromSeconds(7)), (all.StaticTime, all.ConfirmTime));
        Assert.Equal("Out of time. Too many.", all.IncompleteReason);
        Assert.Null(SchedulerResult.Combine([Result(1, null)])!.IncompleteReason);
        Assert.Throws<ArgumentNullException>("results", () => SchedulerResult.Combine(null!));
    }

    [Fact]
    public void Everything_several_reports_say_about_their_run_adds_up()
    {
        MutationReport Report(int filtered, string? reason, string[]? flaky) =>
            new() { ToolVersion = "1", StartedAt = Sample.Start, EndedAt = Sample.Start, Phases = [], Projects = [], Score = MutationScore.From([]), EquivalentFiltered = filtered, Incomplete = reason is not null, IncompleteReason = reason, Untested = reason is null ? null : 3, FlakyTests = flaky };

        MutationReport all = MutationReport.Combine([Report(2, "Out of time.", ["a", "b"]), Report(3, "Too many.", null), Report(0, null, ["b", "c"])], Sample.Start, Sample.Start, new MutationThresholds(80, 60, 0));
        MutationReport complete = MutationReport.Combine([Report(0, null, null)], Sample.Start, Sample.Start, new MutationThresholds(80, 60, 0));

        Assert.Equal((5, true, "Out of time. Too many.", 6), (all.EquivalentFiltered, all.Incomplete, all.IncompleteReason, all.Untested));
        Assert.Equal(["a", "b", "c"], all.FlakyTests!);
        Assert.Equal((false, null, null, null), (complete.Incomplete, complete.IncompleteReason, complete.Untested, complete.FlakyTests));
        Assert.Throws<ArgumentNullException>("reports", () => MutationReport.Combine(null!, default, default, new MutationThresholds(80, 60, 0)));
    }

    [Fact]
    public void A_build_has_no_other_frameworks_unless_it_says_so() =>
        Assert.Empty(new MutationBuildResult { ProjectName = "a", ProjectPath = "a", Language = "a", Mutants = [], Timings = new PhaseTimings() }.OtherTargetFrameworks);
}
