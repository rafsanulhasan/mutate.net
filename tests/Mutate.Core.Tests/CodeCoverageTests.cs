using System.Text.Json;
namespace MutateNet.Core.Tests;

public sealed class CodeCoverageTests
{
    private static CodeCoverage Measured(params (string File, int Line, bool Covered)[] lines)
    {
        var coverage = new CodeCoverage();
        foreach ((string file, int line, bool covered) in lines)
        {
            coverage.AddLine(file, line, covered);
        }

        return coverage;
    }

    private static ReportProject Project(string name, ReportCoverage? coverage) => new(name, name, "csharp", null, [], []) { Coverage = coverage };

    [Fact]
    public void A_figure_has_a_share_only_when_there_is_something_to_cover()
    {
        Assert.Equal(66.67, new CoverageFigure(2, 3).Percent);
        Assert.Null(new CoverageFigure(0, 0).Percent);
    }

    [Fact]
    public void Figures_add_up_and_a_missing_one_adds_nothing()
    {
        CoverageFigure one = new(1, 2), two = new(3, 5);

        Assert.Multiple(
            () => CoverageFigure.Sum([one, two]).ShouldBe(new CoverageFigure(4, 7)),
            () => CoverageFigure.Sum([one, null]).ShouldBe(one),
            () => CoverageFigure.Sum([null, two]).ShouldBe(two),
            () => CoverageFigure.Sum([null, null]).ShouldBeNull());
    }

    [Fact]
    public void A_figure_as_text()
    {
        Assert.Equal("not measured", ReportCoverage.Describe(null));
        Assert.Equal("none", ReportCoverage.Describe(new CoverageFigure(0, 0)));
        Assert.Equal("33.3% (1/3)", ReportCoverage.Describe(new CoverageFigure(1, 3)));
        Assert.Equal(
            "lines 50.0% (1/2) · branches none · methods not measured",
            new ReportCoverage { Lines = new CoverageFigure(1, 2), Branches = new CoverageFigure(0, 0) }.Text());
    }

    [Fact]
    public void One_figure_is_enough_to_be_measured()
    {
        CoverageFigure figure = new(1, 1);

        Assert.False(new ReportCoverage().Measured);
        Assert.True(new ReportCoverage { Lines = figure }.Measured);
        Assert.True(new ReportCoverage { Branches = figure }.Measured);
        Assert.True(new ReportCoverage { Methods = figure }.Measured);
    }

    [Fact]
    public void What_any_measurement_covered_is_covered()
    {
        CodeCoverage first = Measured(("a.cs", 1, true), ("a.cs", 2, false), ("a.cs", 3, false));
        first.AddBranch("a.cs", "x", 1, covered: true);
        first.AddBranch("a.cs", "y", 1, covered: false);
        first.AddMethod("a.cs", "M", covered: false);
        first.AddNote("One.");
        CodeCoverage second = Measured(("a.cs", 1, false), ("a.cs", 2, true), ("b.cs", 1, true));
        second.AddBranch("a.cs", "y", 1, covered: true);
        second.AddBranch("a.cs", "x", 2, covered: false);
        second.AddMethod("a.cs", "M", covered: true);
        second.AddNote("One.");
        second.AddNote("Two.");

        first.Merge(second);
        ReportCoverage report = first.ToReport();

        Assert.Equal(new CoverageFigure(3, 4), report.Lines);
        Assert.Equal(new CoverageFigure(2, 3), report.Branches);
        Assert.Equal(new CoverageFigure(1, 1), report.Methods);
        Assert.Equal("One. Two.", report.Note);
        Assert.Equal(["a.cs", "b.cs"], report.Files!.Select(f => f.Path));
        Assert.Equal(["3"], report.Files![0].UncoveredLines);
        Assert.Equal(["2"], report.Files![0].PartlyCoveredLines);
    }

    [Fact]
    public void A_line_that_never_ran_is_not_partly_covered()
    {
        CodeCoverage coverage = Measured(("a.cs", 1, false));
        coverage.AddBranch("a.cs", "x", 1, covered: false);
        coverage.AddBranch("a.cs", "y", 7, covered: false);

        Assert.Empty(coverage.ToReport().Files!.Single().PartlyCoveredLines);
    }

    [Theory]
    [InlineData(false, false, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    public void A_line_with_a_lambda_that_never_ran_is_partly_covered(bool first, bool second, bool partly)
    {
        CodeCoverage coverage = Measured(("a.cs", 1, true), ("a.cs", 2, false));
        // Without branches too: a lambda is none.
        coverage.HasBranches = false;
        coverage.AddPart("a.cs", "lambda", 1, first);
        coverage.AddPart("a.cs", "other", 2, covered: false);
        var other = new CodeCoverage();
        other.AddPart("a.cs", "lambda", 1, second);

        Should.NotThrow(() => coverage.Merge(other));

        ReportFileCoverage file = coverage.ToReport().Files!.Single();
        Assert.Multiple(
            () => file.PartlyCoveredLines.ShouldBe(partly ? ["1"] : []),
            () => file.Lines.ShouldBe(new CoverageFigure(1, 2)));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void A_figure_that_one_measurement_cannot_tell_is_left_out(bool branches, bool methods)
    {
        CodeCoverage coverage = Measured(("a.cs", 1, true));
        coverage.AddBranch("a.cs", "x", 1, covered: false);
        coverage.AddMethod("a.cs", "M", covered: true);
        coverage.Merge(new CodeCoverage { HasBranches = branches, HasMethods = methods });

        ReportFileCoverage file = coverage.ToReport().Files!.Single();

        Assert.Equal(branches, file.Branches is not null);
        Assert.Equal(branches, file.PartlyCoveredLines.Count > 0);
        Assert.Equal(methods, file.Methods is not null);
    }

    [Fact]
    public void Without_code_there_is_only_a_note()
    {
        var coverage = new CodeCoverage();

        Assert.True(coverage.IsEmpty);
        Assert.Equal(new ReportCoverage { Note = "No code was found to measure." }, coverage.ToReport());
        coverage.AddNote("Why.");
        Assert.Equal(new ReportCoverage { Note = "Why." }, coverage.ToReport());
        Assert.False(Measured(("a.cs", 1, false)).IsEmpty);
        Assert.Null(Measured(("a.cs", 1, false)).ToReport().Note);
    }

    [Theory]
    [InlineData("", "")]
    [InlineData("1", "1")]
    [InlineData("4 3 5 9 9 11 12", "3-5 9 11-12")]
    [InlineData("1 3", "1 3")]
    public void Lines_become_ranges_and_back(string lines, string ranges)
    {
        int[] numbers = [.. lines.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse)];

        Assert.Equal(ranges, string.Join(' ', CodeCoverage.Ranges(numbers)));
        Assert.Equal(numbers.Distinct().Order(), ReportFileCoverage.Expand(ranges.Split(' ')).Order());
    }

    [Fact]
    public void Ranges_of_a_foreign_report_may_be_nonsense() => Assert.Equal([2], ReportFileCoverage.Expand(["x", "5-3", "2", "2-x"]));

    [Fact]
    public void A_report_adds_up_its_projects_and_names_them_in_the_notes()
    {
        ReportCoverage first = Measured(("a.cs", 1, true)).ToReport();
        ReportCoverage none = new() { Note = "Why." };

        Assert.Null(ReportCoverage.Sum([Project("A", null)]));
        Assert.Equal("Why.", ReportCoverage.Sum([Project("A", null), Project("B", none)])!.Note);
        ReportCoverage sum = ReportCoverage.Sum([Project("A", first), Project("B", none), Project("C", first), Project("D", none)])!;
        Assert.Equal("B: Why. D: Why.", sum.Note);
        Assert.Equal(new CoverageFigure(2, 2), sum.Lines);
        Assert.Equal(new CoverageFigure(0, 0), sum.Branches);
        Assert.Equal(new CoverageFigure(0, 0), sum.Methods);
        Assert.Null(sum.Files);
        Assert.Null(ReportCoverage.Sum([Project("A", first)])!.Note);
    }

    [Fact]
    public void Several_reports_in_one_have_the_figures_of_all()
    {
        MutationReport Report(string path, CodeCoverage coverage) => MutationReport.Create(
            "1", Sample.Start, Sample.Start, [Sample.Project(path, path, "csharp", [])], coverage: new Dictionary<string, CodeCoverage> { [path] = coverage });

        MutationReport combined = MutationReport.Combine([Report("/a", Measured(("a.cs", 1, true))), Report("/b", Measured(("b.cs", 1, false)))], Sample.Start, Sample.Start, MutationThresholds.Default);

        Assert.Equal(new CoverageFigure(1, 2), combined.Coverage!.Lines);
        Assert.Equal([1, 0], combined.Projects.Select(p => p.Coverage!.Lines!.Covered));
    }

    [Fact]
    public void Reports_say_why_nothing_was_measured()
    {
        var empty = new CodeCoverage();
        empty.AddNote("Shop.dll has no <symbols>.");
        MutationReport report = MutationReport.Create(
            "1", Sample.Start, Sample.Start, [Sample.Project("Shop", "/shop", "csharp", [Sample.Mutant(1, MutantStatus.Killed)])], coverage: new Dictionary<string, CodeCoverage> { ["/shop"] = empty });

        string html = ReportFormats.Html(report, (_, _) => null);
        Assert.Contains("they check. Shop.dll has no &lt;symbols&gt;.</p>", html, StringComparison.Ordinal);
        Assert.DoesNotContain("tile coverage\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<table class=\"coverage\"", html, StringComparison.Ordinal);
        Assert.Contains("| Lines | not measured | | |", ReportFormats.Markdown(report), StringComparison.Ordinal);
        Assert.Contains("note: Shop.dll has no <symbols>.", ToonReport.Create(report), StringComparison.Ordinal);
        Assert.Contains("Code coverage: not measured. Shop.dll has no <symbols>.", PdfTests.Pdf(report), StringComparison.Ordinal);
    }

    [Fact]
    public void Reports_show_the_figures_there_are_and_why_others_are_missing()
    {
        CodeCoverage partial = CodeCoverage.Parse("""{ "note": "Half of it.", "branches": false, "methods": false, "files": { "a.rs": { "lines": [[1, 1], [2, 0]] } } }""");
        MutationReport report = MutationReport.Create(
            "1", Sample.Start, Sample.Start, [Sample.Project("Shop", "/shop", "rust", [Sample.Mutant(1, MutantStatus.Killed)])], coverage: new Dictionary<string, CodeCoverage> { ["/shop"] = partial });

        string html = ReportFormats.Html(report, (_, _) => null);
        Assert.Multiple(
            () => html.ShouldContain("1 of 2 covered", Case.Sensitive),
            // Branches and methods.
            () => html.Split("<div class=\"tile").Count(t => t.Contains("not measured", StringComparison.Ordinal) && t.Contains(">–<", StringComparison.Ordinal)).ShouldBe(2),
            () => html.ShouldContain("they check. Half of it.</p>", Case.Sensitive));
        string pdf = PdfTests.Pdf(report);
        Assert.Multiple(
            () => pdf.ShouldContain("Code coverage: lines 50.0%", Case.Sensitive),
            () => pdf.ShouldContain("Half of it.", Case.Sensitive));
    }

    [Fact]
    public void Missing_arguments_are_named()
    {
        Assert.Throws<ArgumentNullException>("projects", () => ReportCoverage.Sum(null!));
        Assert.Throws<ArgumentNullException>("ranges", () => ReportFileCoverage.Expand(null!));
        Assert.Throws<ArgumentNullException>("other", () => new CodeCoverage().Merge(null!));
    }

    [Fact]
    public void Not_measured_has_only_the_reason()
    {
        ReportCoverage report = CodeCoverage.NotMeasured("No tool.").ToReport();

        Assert.False(report.Measured);
        Assert.Equal("No tool.", report.Note);
        Assert.Null(report.Files);
    }

    [Fact]
    public void What_the_engines_write_is_read()
    {
        const string Json = """
            {
              "note": "",
              "files": {
                "a.go": { "lines": [[3, 1], [4, 0], [5, 2]], "branches": [["3:0", 3, 1], ["3:1", 3, 0], ["3:2", 3, 1]], "methods": [["Add:3", 1], ["Sub:9", 0], ["Mul:12", 4]], "parts": [["f", 5, 0], ["g", 3, 1]] },
                "b.go": {}, "c.go": { "lines": [[1, 1]] }
              }
            }
            """;

        ReportCoverage report = CodeCoverage.Parse(Json).ToReport();

        Assert.Multiple(
            () => report.Text().ShouldBe("lines 75.0% (3/4) · branches 66.7% (2/3) · methods 66.7% (2/3)"),
            () => report.Note.ShouldBeNull(),
            () => report.Files!.Select(f => f.Path).ShouldBe(["a.go", "c.go"]),
            () => report.Files![0].UncoveredLines.ShouldBe(["4"]),
            () => report.Files![0].PartlyCoveredLines.ShouldBe(["3", "5"]),
            () => CodeCoverage.Parse(Json, new HashSet<string> { "c.go", "d.go" }).ToReport().Files!.Select(f => f.Path).ShouldBe(["c.go"]));
    }

    [Fact]
    public void An_engine_can_say_what_it_cannot_tell()
    {
        ReportCoverage report = CodeCoverage.Parse("""{ "note": "Half of it.", "branches": false, "methods": false, "files": { "a": { "lines": [[1, 0]] } } }""").ToReport();

        Assert.Equal("lines 0.0% (0/1) · branches not measured · methods not measured", report.Text());
        Assert.Equal("Half of it.", report.Note);
    }

    [Theory]
    [InlineData("[1, 1, 0]", true)]
    [InlineData("[1, 0]", true)]
    [InlineData("[1, 1]", false)]
    public void Reports_for_agents_name_the_files_with_gaps(string lines, bool gap)
    {
        // A line that no test runs and one whose ways only partly ran: one of each is a gap too.
        string files = $$"""{ "files": { "a.go": { "lines": [{{string.Join(", ", JsonSerializer.Deserialize<int[]>(lines)!.Select((n, i) => $"[{i + 1}, {n}]"))}}]{{(lines == "[1, 0]" ? ", \"branches\": [[\"a\", 1, 1], [\"b\", 1, 0]]" : "")}} } } }""";
        MutationReport report = MutationReport.Create(
            "1", Sample.Start, Sample.Start, [Sample.Project("Shop", "/shop", "go", [Sample.Mutant(1, MutantStatus.Killed)])], coverage: new Dictionary<string, CodeCoverage> { ["/shop"] = CodeCoverage.Parse(files) });

        ToonReport.Create(report).Contains("coverageGaps", StringComparison.Ordinal).ShouldBe(gap);
    }

    private static MutationReport With(string coverage) => MutationReport.Create(
        "1", Sample.Start, Sample.Start, [Sample.Project("Shop", "/shop", "rust", [Sample.Mutant(1, MutantStatus.Killed)])],
        coverage: new Dictionary<string, CodeCoverage> { ["/shop"] = CodeCoverage.Parse(coverage) });

    [Fact]
    public void Reports_have_no_note_when_there_is_none()
    {
        MutationReport report = With("""{ "branches": false, "files": { "a.rs": { "lines": [[1, 1], [2, 0]] } } }""");

        Assert.Multiple(
            () => ReportFormats.Html(report, (_, _) => null).ShouldContain("they check.</p>", Case.Sensitive),
            () => ReportFormats.Html(report, (_, _) => null).ShouldContain("not measured", Case.Sensitive),
            () => PdfTests.Pdf(report).ShouldContain(" methods none.) Tj", Case.Sensitive));
    }

    [Fact]
    public void Files_with_the_same_coverage_are_in_order_of_their_names()
    {
        string html = ReportFormats.Html(With("""{ "files": { "b.rs": { "lines": [[1, 1]] }, "c.rs": { "lines": [[1, 0]] }, "a.rs": { "lines": [[1, 1]] } } }"""), (_, _) => null);

        int[] places = [.. new[] { "c.rs", "a.rs", "b.rs" }.Select(f => html.IndexOf($"<tr><td>{f}</td>", StringComparison.Ordinal))];
        Assert.Multiple(
            () => places.ShouldBe(places.Order()),
            () => places.ShouldAllBe(p => p > 0));
    }
}
