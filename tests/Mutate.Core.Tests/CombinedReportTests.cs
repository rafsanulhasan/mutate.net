namespace MutateNet.Core.Tests;

public sealed class CombinedReportTests
{
    private static readonly DateTimeOffset s_time = new(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);

    private static Mutant Mutant(int id, MutantStatus status) => new()
    {
        Id = id,
        Key = new MutantKey((ulong)id),
        MutatorId = "rel.lt-to-le",
        Description = "",
        FilePath = "a.cs",
        Location = new SourceLocation(1, 1, 1, 2, 0, 1),
        OriginalText = "<",
        ReplacementText = "<=",
        Status = status,
        KillingTest = status == MutantStatus.Killed ? "T" : null,
    };

    private static MutationReport Report(string project, SchedulerResult? testing, params Mutant[] mutants)
    {
        var timings = new RunTimings();
        timings.Add("host start", TimeSpan.FromMilliseconds(5));
        return MutationReport.Create("1.0", s_time, s_time, [new MutationBuildResult { ProjectName = project, ProjectPath = $"/{project}/x", Language = "csharp", Mutants = mutants, Timings = new PhaseTimings() }], null, testing, timings);
    }

    [Fact]
    public void Mutants_get_ids_of_their_own_and_the_score_covers_every_run()
    {
        Mutant first = Mutant(3, MutantStatus.Killed);
        MutationReport one = Report("One", null, first);
        MutationReport two = Report("Two", new SchedulerResult(1, default, default, 1) { Untested = 2, IncompleteReason = "Out of time." }, Mutant(1, MutantStatus.Survived), Mutant(2, MutantStatus.Killed));

        var all = MutationReport.Combine([one, two, Report("None", null)], s_time, s_time.AddMinutes(1), new MutationThresholds(90, 70, 50));

        Assert.Equal([3, 4, 5], all.Projects.SelectMany(p => p.Files.SelectMany(f => f.Mutants.Select(m => m.Id))));
        Assert.Same(first, all.Projects[0].Files[0].Mutants[0]);
        Assert.Equal(("T", MutantStatus.Killed), (all.Projects[1].Files[0].Mutants[1].KillingTest, all.Projects[1].Files[0].Mutants[1].Status));
        Assert.Equal(1, two.Projects[0].Files[0].Mutants[0].Id);
        Assert.Equal((3, 2), (all.Score.Total, all.Score.Killed));
        Assert.Equal((90, "danger", true), (all.Thresholds!.High, all.Thresholds.Level, all.Thresholds.Passed));
        Assert.Equal((true, "Out of time.", 2), (all.Incomplete, all.IncompleteReason, all.Untested));
        Assert.Equal((15, 3), (Assert.Single(all.Phases).Milliseconds, all.Phases[0].Count));
        Assert.Null(all.FlakyTests);
        Assert.Equal((5, 0), (all.HighestId, Report("None", null).HighestId));
    }

    [Fact]
    public void Test_phases_add_up()
    {
        Assert.Null(SchedulerResult.Combine([]));

        SchedulerResult all = SchedulerResult.Combine(
        [
            new SchedulerResult(2, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), 3, 4, 5) { ConfirmedKills = 1, FlakyTests = ["a", "b"], Concurrency = 4, Untested = 1, IncompleteReason = "Why." },
            new SchedulerResult(20, TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(20), 30, 40, 50) { ConfirmedKills = 10, FlakyTests = ["b"], Concurrency = 2 },
        ])!;

        Assert.Equal((22, TimeSpan.FromSeconds(11), TimeSpan.FromSeconds(22), 33, 44, 55), (all.Tests, all.CoverageTime, all.MutantTime, all.Tested, all.Reused, all.OutOfScope));
        Assert.Equal((11, 4, 1, "Why.", true), (all.ConfirmedKills, all.Concurrency, all.Untested, all.IncompleteReason, all.Incomplete));
        Assert.Equal(["a", "b"], all.FlakyTests);
    }
}
