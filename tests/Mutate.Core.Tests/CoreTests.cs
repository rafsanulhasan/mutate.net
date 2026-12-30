namespace MutateNet.Core.Tests;

public sealed class MutationScoreTests
{
    private static Mutant M(int id, MutantStatus status) => new()
    {
        Id = id,
        Key = default,
        MutatorId = "arith.plus-to-minus",
        Description = "+ to -",
        FilePath = "a.cs",
        Location = default,
        OriginalText = "a + b",
        ReplacementText = "a - b",
        Status = status,
    };

    [Fact]
    public void Stopped_mutants_count_as_killed_and_what_says_nothing_stays_out_of_the_score()
    {
        MutationScore score = MutationScore.From(
        [
            M(1, MutantStatus.Killed), M(2, MutantStatus.Timeout), M(3, MutantStatus.Survived),
            M(4, MutantStatus.NoCoverage), M(5, MutantStatus.CompileError), M(6, MutantStatus.Ignored),
            M(7, MutantStatus.HitLimit), M(8, MutantStatus.HitLimit), M(9, MutantStatus.Killed), M(10, MutantStatus.Unconfirmed),
        ]);

        Assert.Equal((7, 3, 5, MutationScore.StopsCount), (score.Total, score.NotCounted, score.Detected, score.ScoringRule));
        Assert.Equal((1, 2, 1, 1), (score.Timeout, score.HitLimit, score.CompileError, score.Unconfirmed));
        // Two killed, three stopped, one survived, one without coverage.
        Assert.Equal(500.0 / 7, score.Score!.Value, 10);
        Assert.Equal(500.0 / 6, score.CoveredScore!.Value, 10);
    }

    [Fact]
    public void The_rule_of_preview_8_leaves_stopped_mutants_out()
    {
        var score = new MutationScore(Killed: 2, Survived: 1, Timeout: 1, HitLimit: 2, NoCoverage: 1, CompileError: 1, RuntimeError: 0, Ignored: 1, Pending: 0, Unconfirmed: 0, MutationScore.StopsLeftOut);

        Assert.Multiple(
            () => (score.Total, score.NotCounted, score.Detected).ShouldBe((4, 5, 2)),
            () => score.Score.ShouldBe(50),
            () => score.CoveredScore!.Value.ShouldBe(200.0 / 3, 1e-10));
    }

    [Fact]
    public void A_score_without_a_rule_number_was_written_by_an_older_version()
    {
        const string Old = """{ "killed": 2, "survived": 1, "timeout": 1, "hitLimit": 2, "noCoverage": 1, "compileError": 1, "runtimeError": 0, "ignored": 1, "pending": 0 }""";

        MutationScore score = System.Text.Json.JsonSerializer.Deserialize<MutationScore>(Old, System.Text.Json.JsonSerializerOptions.Web)!;

        (score.Total, score.NotCounted, score.Score).ShouldBe((4, 5, 50));
    }

    [Fact]
    public void A_sum_keeps_the_older_rule_when_one_part_has_it()
    {
        MutationScore now = MutationScore.From([M(1, MutantStatus.Killed), M(2, MutantStatus.Timeout), M(3, MutantStatus.Survived)]);
        MutationScore before = now with { ScoringRule = MutationScore.StopsLeftOut };

        Assert.Multiple(
            () => MutationScore.Sum([now, now]).Score!.Value.ShouldBe(400.0 / 6, 1e-10),
            () => MutationScore.Sum([now, before]).Score.ShouldBe(50),
            () => Should.Throw<ArgumentNullException>(() => MutationScore.Sum(null!)).ParamName.ShouldBe("scores"));
    }

    [Fact]
    public void Score_is_null_without_valid_mutants() =>
        Assert.Null(MutationScore.From([M(1, MutantStatus.CompileError)]).Score);
}

public sealed class MutantKeyTests
{
    [Fact]
    public void Same_parts_give_the_same_key_and_the_key_round_trips()
    {
        MutantKey a = MutantKeyBuilder.Create().Append("file.cs").Append("arith").Append(3).Build();
        MutantKey b = MutantKeyBuilder.Create().Append("file.cs").Append("arith").Append(3).Build();
        Assert.Equal(a, b);
        Assert.Equal(a, MutantKey.Parse(a.ToString()));
        Assert.Equal(32, a.ToString().Length);
    }

    [Fact]
    public void Text_parts_are_length_prefixed()
    {
        MutantKey ab = MutantKeyBuilder.Create().Append("ab").Append("c").Build();
        MutantKey abc = MutantKeyBuilder.Create().Append("a").Append("bc").Build();
        Assert.NotEqual(ab, abc);
    }
}

public sealed class GlobTests
{
    [Theory]
    [InlineData("**/*.cs", "src/Calc.cs", true)]
    [InlineData("**/*.cs", "Calc.cs", true)]
    [InlineData("src/*.cs", "src/deep/Calc.cs", false)]
    [InlineData("src/**/Calc.cs", "src/a/b/Calc.cs", true)]
    [InlineData("Services/*Service.cs", "services/OrderService.cs", true)]
    [InlineData("**/Generated/**", "src/Generated/X.cs", true)]
    [InlineData("C?lc.cs", "Calc.cs", true)]
    public void Globs_match_relative_paths(string pattern, string path, bool expected) =>
        Assert.Equal(expected, new Glob(pattern).IsMatch(path));

    [Fact]
    public void Backslashes_are_normalized() =>
        Assert.True(new Glob("src/**/*.cs").IsMatch(@"src\a\Calc.cs"));
}

public sealed class ReportTests
{
    [Fact]
    public async Task Report_round_trips_through_json()
    {
        var timings = new PhaseTimings();
        timings.Add("generate", TimeSpan.FromMilliseconds(12));
        var result = new MutationBuildResult
        {
            ProjectName = "Calc",
            ProjectPath = "Calc.csproj",
            Language = "csharp",
            Mutants =
            [
                new Mutant
                {
                    Id = 1,
                    Key = MutantKeyBuilder.Create().Append("x").Build(),
                    MutatorId = "arith.plus-to-minus",
                    Description = "+ to -",
                    FilePath = "Calc.cs",
                    Location = new SourceLocation(3, 5, 3, 10, 40, 5),
                    OriginalText = "a + b",
                    ReplacementText = "a - b",
                    Status = MutantStatus.CompileError,
                    StatusReason = "CS0019",
                },
            ],
            Timings = timings,
        };
        MutationReport report = MutationReport.Create("0.1.0", DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, [result]);

        using var stream = new MemoryStream();
        await report.WriteAsync(stream, TestContext.Current.CancellationToken);
        string json = System.Text.Encoding.UTF8.GetString(stream.ToArray());
        Assert.Contains("\"status\": \"CompileError\"", json, StringComparison.Ordinal);
        Assert.Contains("\"mutatorId\": \"arith.plus-to-minus\"", json, StringComparison.Ordinal);

        stream.Position = 0;
        MutationReport? read = await MutationReport.ReadAsync(stream, TestContext.Current.CancellationToken);
        Assert.NotNull(read);
        Mutant mutant = Assert.Single(Assert.Single(Assert.Single(read.Projects).Files).Mutants);
        Assert.Equal(result.Mutants[0].Key, mutant.Key);
        Assert.Equal(MutantStatus.CompileError, mutant.Status);
        Assert.Equal(1, read.Score.CompileError);
    }
}
