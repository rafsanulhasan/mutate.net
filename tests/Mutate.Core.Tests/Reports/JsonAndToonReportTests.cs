using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace MutateNet.Core.Tests;

public sealed class JsonAndToonReportTests
{
    private static async Task<string> JsonAsync(MutationReport report)
    {
        using var stream = new MemoryStream();
        await report.WriteAsync(stream, TestContext.Current.CancellationToken);
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    [Fact]
    public async Task Json_of_a_run_with_every_outcome() => Approved.Matches("full.json", await JsonAsync(Sample.Full()));

    [Fact]
    public void Toon_of_a_run_with_every_outcome() => Approved.Matches("full.toon", ToonReport.Create(Sample.Full()));

    [Fact]
    public void Toon_leaves_out_columns_that_no_mutant_uses() =>
        Assert.Contains(
            "mutants[1]{id,line,column,status,mutator,original,replacement}:\n",
            ToonReport.Create(Sample.Report(Sample.Mutant(1, MutantStatus.Survived))),
            StringComparison.Ordinal);

    [Fact]
    public void Toon_says_that_a_run_is_incomplete_even_without_a_reason()
    {
        MutationReport report = Copy(Sample.Report(), new MutationScore(1, 799, 0, 0, 0, 0, 0, 0, 0, 0, MutationScore.StopsCount));

        JsonObject json = ToonReport.ToJson(report, null);

        Assert.Equal("yes", json["incomplete"]!.GetValue<string>());
        // 0.125 %, rounded like the other reports do.
        Assert.Equal(0.13, json["score"]!.GetValue<double>());
        Assert.Equal(0.13, json["coveredScore"]!.GetValue<double>());
    }

    private static MutationReport Copy(MutationReport report, MutationScore score) => new()
    {
        ToolVersion = report.ToolVersion,
        StartedAt = report.StartedAt,
        EndedAt = report.EndedAt,
        Phases = report.Phases,
        Projects = report.Projects,
        Score = score,
        Incomplete = true,
    };

    [Fact]
    public void Files_are_sorted_and_projects_and_phases_keep_their_order()
    {
        var timings = new PhaseTimings();
        timings.Add("load", TimeSpan.FromMilliseconds(5), new ResourceUse(100, TimeSpan.FromMilliseconds(3)));
        timings.Add("emit", TimeSpan.FromMilliseconds(7));
        var run = new RunTimings();
        run.Add("test", TimeSpan.FromMilliseconds(9), 2);
        EquivalentMutant equivalent = new("a.cs", 1, "m", "f", "a", "b");

        MutationReport report = MutationReport.Create(
            "1",
            Sample.Start,
            Sample.Start,
            [
                new MutationBuildResult
                {
                    ProjectName = "First",
                    ProjectPath = "/first",
                    Language = "csharp",
                    Mutants = [Sample.Mutant(2, MutantStatus.Killed, file: "b.cs"), Sample.Mutant(3, MutantStatus.Killed, file: "a.cs"), Sample.Mutant(1, MutantStatus.Killed, file: "a.cs")],
                    EquivalentMutants = [equivalent],
                    Timings = timings,
                },
                Sample.Project("Second", "/second", "go", []),
            ],
            timings: run);

        Assert.Equal(["First", "Second"], report.Projects.Select(p => p.Name));
        Assert.Equal(["a.cs", "b.cs"], report.Projects[0].Files.Select(f => f.Path));
        Assert.Equal([1, 3], report.Projects[0].Files[0].Mutants.Select(m => m.Id));
        Assert.Equal([equivalent], report.Projects[0].EquivalentMutants);
        Assert.Null(report.Projects[1].EquivalentMutants);
        Assert.Equal(1, report.EquivalentFiltered);
        Assert.Equal(
            [
                new ReportPhase("First:load", 5) { AllocatedBytes = 100, CpuMilliseconds = 3 },
                new ReportPhase("First:emit", 7),
                new ReportPhase("run:test", 9) { Count = 2 },
            ],
            report.Phases);
    }

    [Theory]
    [InlineData(0, 0, false)]
    [InlineData(1, 0, true)]
    [InlineData(0, 1, true)]
    public void Flaky_tests_are_listed_when_kills_were_confirmed(int confirmed, int retested, bool listed)
    {
        var testing = new SchedulerResult(1, TimeSpan.Zero, TimeSpan.Zero, 1) { ConfirmedKills = confirmed, RetestedKills = retested, FlakyTests = ["T"] };

        MutationReport report = MutationReport.Create("1", Sample.Start, Sample.Start, [], testing: testing);

        Assert.Equal(listed ? ["T"] : null, report.FlakyTests);
        Assert.False(report.Incomplete);
    }

    [Fact]
    public void Percentages_round_halves_away_from_zero()
    {
        // 1 of 800 is 0.125 %.
        ReportPercentages percentages = ReportPercentages.From(new MutationScore(1, 799, 0, 0, 0, 5, 5, 5, 0, 5, MutationScore.StopsCount));

        Assert.Equal(new ReportPercentages(0.13, 0, 0, 99.88, 0, 0, 0.13, 0.13), percentages);
    }

    [Fact]
    public async Task A_mutant_key_must_be_a_string()
    {
        string json = (await JsonAsync(Sample.Report(Sample.Mutant(1, MutantStatus.Killed)))).Replace("\"00000000000000000000000000000001\"", "null", StringComparison.Ordinal);

        JsonException error = await Assert.ThrowsAsync<JsonException>(
            () => MutationReport.ReadAsync(new MemoryStream(Encoding.UTF8.GetBytes(json)), TestContext.Current.CancellationToken));

        Assert.StartsWith("A mutant key must be a string.", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Missing_arguments_are_named()
    {
        Assert.Throws<ArgumentNullException>("results", () => MutationReport.Create("1", default, default, null!));
        Assert.Throws<ArgumentNullException>("thresholds", () => ReportThresholds.From(null!, 1));
        Assert.Throws<ArgumentNullException>("writer", () => new MutantKeyJsonConverter().Write(null!, default, JsonSerializerOptions.Default));
        Assert.Throws<ArgumentNullException>("report", () => ToonReport.Create(null!));
        Assert.Throws<ArgumentNullException>("mutants", () => MutationScore.From(null!));
    }

    [Fact]
    public void Pending_mutants_count_and_the_other_outcomes_do_not()
    {
        var score = new MutationScore(Killed: 1, Survived: 2, Timeout: 4, HitLimit: 8, NoCoverage: 16, CompileError: 32, RuntimeError: 64, Ignored: 128, Pending: 256, Unconfirmed: 512, ScoringRule: MutationScore.StopsCount);

        Assert.Equal(287, score.Total);
        Assert.Equal(736, score.NotCounted);
        Assert.Equal(100.0 / 287, score.PercentOfTotal(1));
    }

    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(100, 100, 100)]
    [InlineData(60, 60, 60)]
    public void Thresholds_at_the_ends_of_their_range_are_valid(double high, double low, double breakAt) =>
        Assert.Null(new MutationThresholds(high, low, breakAt).Validate());

    [Fact]
    public void Thresholds_say_what_is_wrong()
    {
        Assert.Equal("Thresholds must be between 0 and 100.", new MutationThresholds(80, 60, 101).Validate());
        Assert.Equal("The low threshold (70) must not be above the high threshold (60).", new MutationThresholds(60, 70).Validate());
    }

    [Fact]
    public void Without_a_break_threshold_no_score_is_too_low() => Assert.False(new MutationThresholds(80, 60, 0).Breaks(-1));
}
