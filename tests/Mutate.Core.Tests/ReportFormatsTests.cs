namespace MutateNet.Core.Tests;

public sealed class ReportFormatsTests
{
    private static Mutant M(int id, int line, MutantStatus status, string original = "a < b", string replacement = "a <= b") => new()
    {
        Id = id,
        Key = new MutantKey((ulong)id),
        MutatorId = "rel.lt-to-le",
        Description = "< to <=",
        FilePath = "src/Calc.cs",
        Location = new SourceLocation(line, 5, line, 10, 0, 5),
        OriginalText = original,
        ReplacementText = replacement,
        Status = status,
        CoveringTests = 2,
    };

    private static MutationReport Report(params Mutant[] mutants) => Report(null, mutants);

    private static MutationReport Report(MutationThresholds? thresholds, params Mutant[] mutants) =>
        MutationReport.Create("1.0.0", DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch.AddSeconds(3), [new MutationBuildResult
        {
            ProjectName = "Calc",
            ProjectPath = "/repo/Calc.csproj",
            Language = "csharp",
            Mutants = mutants,
            Timings = new PhaseTimings(),
        }], thresholds);

    // 2 killed, 1 survived, 1 no coverage: score 50%, covered score 66.7%.
    private static Mutant[] Mixed() =>
        [M(1, 2, MutantStatus.Killed), M(2, 3, MutantStatus.Killed), M(3, 4, MutantStatus.Survived), M(4, 5, MutantStatus.NoCoverage)];

    [Fact]
    public void Markdown_lists_the_score_and_every_survivor()
    {
        string markdown = ReportFormats.Markdown(Report(M(1, 3, MutantStatus.Killed), M(2, 4, MutantStatus.Survived, "x | y", "x & y")));

        Assert.Contains("**Score 50.0%**", markdown, StringComparison.Ordinal);
        Assert.Contains("| Killed | 1 | 50.0% |", markdown, StringComparison.Ordinal);
        Assert.Contains("| Survived | 1 | 50.0% |", markdown, StringComparison.Ordinal);
        Assert.Contains("| **Total** | **2** | 100% |", markdown, StringComparison.Ordinal);
        Assert.Contains("| `src/Calc.cs:4` | `x \\| y` → `x & y` | rel.lt-to-le | 2 |", markdown, StringComparison.Ordinal);
    }

    [Fact]
    public void Html_marks_mutated_lines_and_escapes_source()
    {
        string html = ReportFormats.Html(
            Report(M(1, 2, MutantStatus.Survived, "a < b", "a <= b")),
            (_, _) => "class C\n{ bool F(int a, int b) => a < b; }\n");

        Assert.StartsWith("<!DOCTYPE html>", html, StringComparison.Ordinal);
        Assert.Contains("<tr class=\"line survived\"><td class=\"n\">2</td>", html, StringComparison.Ordinal);
        Assert.Contains("{ bool F(int a, int b) =&gt; a &lt; b; }", html, StringComparison.Ordinal);
        Assert.Contains("<code>a &lt;= b</code>", html, StringComparison.Ordinal);
        Assert.DoesNotContain("a < b; }", html, StringComparison.Ordinal);
    }

    [Fact]
    public void Html_lists_mutants_when_the_source_cannot_be_read()
    {
        string html = ReportFormats.Html(Report(M(1, 2, MutantStatus.Killed)), (_, _) => null);

        Assert.Contains("Source not available", html, StringComparison.Ordinal);
        Assert.Contains("<span class=\"status killed\">Killed</span>", html, StringComparison.Ordinal);
    }

    [Fact]
    public void Markdown_shows_every_outcome_as_a_count_and_a_share_and_lists_the_rest_apart()
    {
        string markdown = ReportFormats.Markdown(Report([.. Mixed(), M(5, 6, MutantStatus.CompileError), M(6, 6, MutantStatus.Ignored), M(7, 6, MutantStatus.Timeout), M(8, 6, MutantStatus.RuntimeError), M(9, 6, MutantStatus.Unconfirmed)]));

        Assert.Contains("| Killed | 2 | 40.0% |", markdown, StringComparison.Ordinal);
        Assert.Contains("| Survived | 1 | 20.0% |", markdown, StringComparison.Ordinal);
        Assert.Contains("| Timeout | 1 | 20.0% |", markdown, StringComparison.Ordinal);
        Assert.Contains("| No coverage | 1 | 20.0% |", markdown, StringComparison.Ordinal);
        Assert.Contains("| Runtime error | 1 |", markdown, StringComparison.Ordinal);
        Assert.Contains("| Compile error | 1 |", markdown, StringComparison.Ordinal);
        Assert.Contains("| Ignored | 1 |", markdown, StringComparison.Ordinal);
        Assert.Contains("| Unconfirmed | 1 |", markdown, StringComparison.Ordinal);
        Assert.Contains("covered code 75.0%", markdown, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(40, 30, 0, "✅ good: at or above high 40%", "passed")]
    [InlineData(60, 40, 0, "⚠ warning: between low 40% and high 60%", "passed")]
    [InlineData(80, 60, 0, "❌ bad: below low 60%", "passed")]
    [InlineData(40, 30, 55.5, "❌ below break 55.5%: the run fails", "failed")]
    public void Markdown_judges_the_score_by_the_thresholds(double high, double low, double breakAt, string verdict, string result)
    {
        string markdown = ReportFormats.Markdown(Report(new MutationThresholds(high, low, breakAt), Mixed()));

        Assert.Contains($"**Score 50.0%** {verdict}", markdown, StringComparison.Ordinal);
        Assert.Contains($"Thresholds: high {high}% · low {low}% · break {(breakAt > 0 ? breakAt.ToString(System.Globalization.CultureInfo.InvariantCulture) + "%" : "off")} · **{result}**", markdown, StringComparison.Ordinal);
    }

    [Fact]
    public void Explicit_thresholds_win_over_the_reports_own()
    {
        MutationReport report = Report(new MutationThresholds(40, 30), Mixed());

        Assert.Contains("✅ good", ReportFormats.Markdown(report), StringComparison.Ordinal);
        Assert.Contains("❌ bad", ReportFormats.Markdown(report, thresholds: new MutationThresholds(90, 70)), StringComparison.Ordinal);
    }

    [Fact]
    public void Breakdown_is_one_line_of_shares_and_counts()
    {
        MutationScore score = Report([.. Mixed(), M(5, 6, MutantStatus.CompileError)]).Score;

        Assert.Equal("Killed 50.0% (2) · Survived 25.0% (1) · No coverage 25.0% (1)", ReportFormats.Breakdown(score));
        Assert.Equal("Compile error 1", ReportFormats.NotCountedLine(score));
    }

    [Fact]
    public void Html_shows_the_thresholds_and_whether_the_score_passed()
    {
        string passed = ReportFormats.Html(Report(new MutationThresholds(70, 40, 30), Mixed()), (_, _) => null);
        string failed = ReportFormats.Html(Report(new MutationThresholds(70, 40, 60), Mixed()), (_, _) => null);

        Assert.Contains("Thresholds: high 70% &#183; low 40% &#183; break 30%", passed, StringComparison.Ordinal);
        Assert.Contains("<span class=\"pill pass\">✅ passed</span>", passed, StringComparison.Ordinal);
        Assert.Contains("<span class=\"tick break\" style=\"left:30%\">", passed, StringComparison.Ordinal);
        Assert.Contains("<span class=\"fill warning\" style=\"width:50%\">", passed, StringComparison.Ordinal);
        Assert.Contains("<span class=\"pill fail\">❌ failed: below break</span>", failed, StringComparison.Ordinal);
        Assert.Contains("<div class=\"tile score danger\"><span class=\"value\">50.0%</span>", failed, StringComparison.Ordinal);
    }

    [Fact]
    public void Html_draws_the_outcomes_as_a_stacked_bar_with_a_legend_for_the_run_and_each_file()
    {
        string html = ReportFormats.Html(Report(Mixed()), (_, _) => null);

        Assert.Contains("<span class=\"bar\" role=\"img\" aria-label=\"Killed 50.0% (2), Survived 25.0% (1), No coverage 25.0% (1)\"><span class=\"seg killed\" style=\"flex-grow:2\" title=\"Killed: 2 (50.0%)\"></span>", html, StringComparison.Ordinal);
        Assert.DoesNotContain("seg timeout", html, StringComparison.Ordinal);
        Assert.Contains("<li><i class=\"sw timeout\"></i>Timeout <b>0%</b> <span class=\"n\">0</span></li>", html, StringComparison.Ordinal);
        Assert.Contains("<li><i class=\"sw survived\"></i>Survived <b>25.0%</b> <span class=\"n\">1</span></li>", html, StringComparison.Ordinal);
        Assert.Contains("<span class=\"bar mini\" role=\"img\"", html, StringComparison.Ordinal);
        Assert.Contains("2 killed (50.0%) &#183; 1 survived (25.0%) &#183; 1 no coverage (25.0%) &#183; 4 total", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Json_report_records_thresholds_and_percentages_and_reads_older_reports()
    {
        MutationReport report = Report(new MutationThresholds(70, 40, 30), Mixed());
        using var stream = new MemoryStream();
        await report.WriteAsync(stream, TestContext.Current.CancellationToken);
        using (var json = System.Text.Json.JsonDocument.Parse(stream.ToArray()))
        {
            var root = json.RootElement;
            Assert.Equal(70, root.GetProperty("thresholds").GetProperty("high").GetDouble());
            Assert.Equal(40, root.GetProperty("thresholds").GetProperty("low").GetDouble());
            Assert.Equal(30, root.GetProperty("thresholds").GetProperty("break").GetDouble());
            Assert.Equal("warning", root.GetProperty("thresholds").GetProperty("level").GetString());
            Assert.True(root.GetProperty("thresholds").GetProperty("passed").GetBoolean());
            Assert.Equal(50, root.GetProperty("percentages").GetProperty("killed").GetDouble());
            Assert.Equal(25, root.GetProperty("percentages").GetProperty("noCoverage").GetDouble());
            Assert.Equal(50, root.GetProperty("percentages").GetProperty("mutationScore").GetDouble());
            Assert.Equal(66.67, root.GetProperty("percentages").GetProperty("coveredScore").GetDouble());
        }

        stream.Position = 0;
        MutationReport? read = await MutationReport.ReadAsync(stream, TestContext.Current.CancellationToken);
        Assert.Equal(new MutationThresholds(70, 40, 30), read?.Thresholds?.ToThresholds());

        // A report from before thresholds and percentages were recorded still reads, and renders with the defaults.
        string older = """{ "schemaVersion": 1, "toolVersion": "1.0.0-preview4", "startedAt": "2026-01-01T00:00:00Z", "endedAt": "2026-01-01T00:00:01Z", "phases": [], "projects": [], "score": { "total": 0, "killed": 0, "survived": 0, "timeout": 0, "noCoverage": 0, "compileError": 0, "runtimeError": 0, "ignored": 0, "pending": 0 } }""";
        MutationReport? old = await MutationReport.ReadAsync(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(older)), TestContext.Current.CancellationToken);
        Assert.NotNull(old);
        Assert.Null(old.Thresholds);
        Assert.Null(old.Percentages);
        Assert.Equal(MutationThresholds.Default, ReportFormats.ThresholdsFor(old, null));
        Assert.Contains("break off", ReportFormats.Markdown(old), StringComparison.Ordinal);
    }

    [Fact]
    public void Html_colours_the_score_by_the_thresholds()
    {
        MutationReport report = Report(M(1, 2, MutantStatus.Killed), M(2, 3, MutantStatus.Killed), M(3, 4, MutantStatus.Survived));

        Assert.Contains("<div class=\"tile score warning\"><span class=\"value\">66.7%</span>", ReportFormats.Html(report, (_, _) => null), StringComparison.Ordinal);
        Assert.Contains("<div class=\"tile score good\"><span class=\"value\">66.7%</span>", ReportFormats.Html(report, (_, _) => null, new MutationThresholds(60, 50)), StringComparison.Ordinal);
        Assert.Contains("<span class=\"fscore danger\">66.7%</span>", ReportFormats.Html(report, (_, _) => null, new MutationThresholds(90, 70)), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(80, "good")]
    [InlineData(79.9, "warning")]
    [InlineData(60, "warning")]
    [InlineData(59.9, "danger")]
    public void Thresholds_classify_scores(double score, string level)
    {
        Assert.Equal(level, MutationThresholds.Default.Classify(score));
    }

    [Fact]
    public void Break_fails_only_below_a_set_threshold_with_a_score()
    {
        Assert.False(MutationThresholds.Default.Breaks(10));
        Assert.True(new MutationThresholds(Break: 50).Breaks(49.9));
        Assert.False(new MutationThresholds(Break: 50).Breaks(50));
        Assert.False(new MutationThresholds(Break: 50).Breaks(null));
    }

    [Theory]
    [InlineData(80, 60, 0, true)]
    [InlineData(60, 80, 0, false)]
    [InlineData(80, 60, 70, true)]
    [InlineData(80, 60, 101, false)]
    [InlineData(120, 60, 0, false)]
    [InlineData(80, -1, 0, false)]
    public void Thresholds_must_be_in_range_and_order(double high, double low, double breakAt, bool valid)
    {
        Assert.Equal(valid, new MutationThresholds(high, low, breakAt).Validate() is null);
    }

    [Fact]
    public void Stryker_report_follows_the_mutation_testing_report_schema()
    {
        Mutant killed = M(1, 2, MutantStatus.Killed);
        killed.KillingTest = "CalcTests.Compares";
        Mutant survived = M(2, 3, MutantStatus.Survived);
        Mutant noCoverage = M(3, 3, MutantStatus.NoCoverage);
        noCoverage.StatusReason = "No test reaches it.";
        MutationReport report = Report(killed, survived, noCoverage, M(4, 3, MutantStatus.CompileError), M(5, 3, MutantStatus.RuntimeError),
            M(6, 3, MutantStatus.Timeout), M(7, 3, MutantStatus.Ignored), M(8, 3, MutantStatus.Pending), M(9, 3, MutantStatus.HitLimit));

        using var json = System.Text.Json.JsonDocument.Parse(
            StrykerReport.Create(report, new MutationThresholds(85, 65, 50), (_, path) => path == "src/Calc.cs" ? "class Calc {}\n" : null).ToJson());
        var root = json.RootElement;

        Assert.Equal("2", root.GetProperty("schemaVersion").GetString());
        Assert.Equal(85, root.GetProperty("thresholds").GetProperty("high").GetDouble());
        Assert.Equal(65, root.GetProperty("thresholds").GetProperty("low").GetDouble());
        Assert.False(root.GetProperty("thresholds").TryGetProperty("break", out _));
        Assert.Equal("mutate.net", root.GetProperty("framework").GetProperty("name").GetString());
        Assert.Equal("1.0.0", root.GetProperty("framework").GetProperty("version").GetString());
        Assert.Equal(Path.GetDirectoryName(Path.GetFullPath("/repo/Calc.csproj")), root.GetProperty("projectRoot").GetString());

        var file = root.GetProperty("files").GetProperty("src/Calc.cs");
        Assert.Equal("csharp", file.GetProperty("language").GetString());
        Assert.Equal("class Calc {}\n", file.GetProperty("source").GetString());
        var mutants = file.GetProperty("mutants").EnumerateArray().ToList();
        Assert.Equal(
            ["Killed", "Survived", "NoCoverage", "CompileError", "RuntimeError", "Timeout", "Ignored", "Pending", "Timeout"],
            mutants.Select(m => m.GetProperty("status").GetString()));

        var first = mutants[0];
        Assert.Equal("1", first.GetProperty("id").GetString());
        Assert.Equal("rel.lt-to-le", first.GetProperty("mutatorName").GetString());
        Assert.Equal("a <= b", first.GetProperty("replacement").GetString());
        Assert.Equal(2, first.GetProperty("location").GetProperty("start").GetProperty("line").GetInt32());
        Assert.Equal(5, first.GetProperty("location").GetProperty("start").GetProperty("column").GetInt32());
        Assert.Equal(10, first.GetProperty("location").GetProperty("end").GetProperty("column").GetInt32());
        Assert.Equal(["CalcTests.Compares"], first.GetProperty("killedBy").EnumerateArray().Select(t => t.GetString()));
        Assert.Equal(2, mutants[1].GetProperty("testsCompleted").GetInt32());
        Assert.Equal("No test reaches it.", mutants[2].GetProperty("statusReason").GetString());
        Assert.Equal("CalcTests.Compares", root.GetProperty("testFiles").GetProperty("").GetProperty("tests")[0].GetProperty("id").GetString());
    }

    [Theory]
    [InlineData("src/app.ts", "typescript")]
    [InlineData("src/add.S", "asm")]
    [InlineData("src/add.asm", "asm")]
    [InlineData("lib/calc.js", "javascript")]
    [InlineData("src/lib.rs", "rust")]
    [InlineData("calc.go", "go")]
    [InlineData("calc/core.py", "python")]
    public void Stryker_report_names_each_language(string path, string language)
    {
        Mutant mutant = M(1, 1, MutantStatus.Survived);
        var report = MutationReport.Create("1.0.0", DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, [new MutationBuildResult
        {
            ProjectName = "p",
            ProjectPath = "/repo/project.file",
            Language = "other",
            Mutants = [new Mutant { Id = 1, Key = mutant.Key, MutatorId = "x", Description = "x", FilePath = path, Location = mutant.Location, OriginalText = "a", ReplacementText = "b" }],
            Timings = new PhaseTimings(),
        }]);

        using var json = System.Text.Json.JsonDocument.Parse(StrykerReport.Create(report, MutationThresholds.Default, (_, _) => null).ToJson());

        var file = json.RootElement.GetProperty("files").GetProperty(path);
        Assert.Equal(language, file.GetProperty("language").GetString());
        Assert.Equal("", file.GetProperty("source").GetString());
        Assert.Equal("Pending", file.GetProperty("mutants")[0].GetProperty("status").GetString());
    }
}
