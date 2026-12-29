using System.Text.RegularExpressions;

namespace MutateNet.Core.Tests;

public sealed partial class MarkdownAndHtmlTests
{
    // The page without its style sheet and script, which are constants: a new colour is not a new report.
    private static string Html(MutationReport report, Func<ReportProject, string, string?>? readSource = null) =>
        Constants().Replace(ReportFormats.Html(report, readSource ?? ((_, _) => null)), "$1...$2");

    [GeneratedRegex("(<style>|<script>).*?(</style>|</script>)", RegexOptions.Singleline)]
    private static partial Regex Constants();

    [Fact]
    public void Markdown_of_a_run_with_every_outcome() => Approved.Matches("full.md", ReportFormats.Markdown(Sample.Full()));

    [Fact]
    public void Markdown_of_a_run_without_mutants() => Approved.Matches("empty.md", ReportFormats.Markdown(Sample.Report()));

    [Fact]
    public void Html_of_a_run_with_every_outcome() => Approved.Matches("full.html", Html(Sample.Full(), Sample.FullSource));

    [Fact]
    public void Html_of_a_run_without_mutants() => Approved.Matches("empty.html", Html(Sample.Report()));

    [Fact]
    public void Html_has_its_style_sheet_and_script_inside()
    {
        string html = ReportFormats.Html(Sample.Report(), (_, _) => null).ReplaceLineEndings("\n");

        Assert.Contains("<style>\n:root {", html, StringComparison.Ordinal);
        Assert.Contains("</main><script>\ndocument.querySelectorAll('.badge')", html, StringComparison.Ordinal);
    }

    [Fact]
    public void Markdown_lists_as_many_survivors_as_asked_for()
    {
        MutationReport report = Sample.Report(Sample.Mutant(1, MutantStatus.Survived), Sample.Mutant(2, MutantStatus.Survived, 2), Sample.Mutant(3, MutantStatus.Survived, 3));

        string two = ReportFormats.Markdown(report, maxSurvivors: 2).ReplaceLineEndings("\n");
        string three = ReportFormats.Markdown(report, maxSurvivors: 3);

        Assert.EndsWith("| `Calc.cs:2` | `a < b` → `a <= b` | rel.lt-to-le |  |\n\n…and 1 more in the full report.\n", two, StringComparison.Ordinal);
        Assert.Contains("| `Calc.cs:3` |", three, StringComparison.Ordinal);
        Assert.DoesNotContain("more in the full report", three, StringComparison.Ordinal);
    }

    [Fact]
    public void Markdown_counts_reused_verdicts_over_every_file()
    {
        Mutant[] mutants = [Sample.Mutant(1, MutantStatus.Killed), Sample.Mutant(2, MutantStatus.Killed, file: "Other.cs"), Sample.Mutant(3, MutantStatus.Killed, file: "Other.cs")];
        foreach (Mutant mutant in mutants)
        {
            mutant.Reused = true;
        }

        Assert.Contains("3 verdicts were reused from an earlier run", ReportFormats.Markdown(Sample.Report(mutants)), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(MutantStatus.Survived, "survived")]
    [InlineData(MutantStatus.NoCoverage, "nocoverage")]
    [InlineData(MutantStatus.RuntimeError, "other")]
    [InlineData(MutantStatus.Timeout, "timeout")]
    [InlineData(MutantStatus.HitLimit, "hitlimit")]
    [InlineData(MutantStatus.Killed, "killed")]
    public void Html_marks_a_line_by_its_worst_outcome(MutantStatus status, string css)
    {
        // From the worst to the best; a line with this one and all that are better is marked by this one.
        MutantStatus[] order = [MutantStatus.Survived, MutantStatus.NoCoverage, MutantStatus.RuntimeError, MutantStatus.Timeout, MutantStatus.HitLimit, MutantStatus.Killed, MutantStatus.Ignored];
        int next = 0;
        Mutant[] mutants = [.. order[Array.IndexOf(order, status)..].Reverse().Select(s => Sample.Mutant(++next, s))];

        string html = Html(Sample.Report(mutants), (_, _) => "code");

        Assert.Contains($"<tr class=\"line {css}\"><td class=\"n\">1</td><td class=\"b\"><button class=\"badge {css}\" aria-expanded=\"{(css == "survived" ? "true" : "false")}\" aria-label=\"{mutants.Length} mutants on line 1\">", html, StringComparison.Ordinal);
        Assert.Contains(css == "survived" ? "<tr class=\"mutants\"><td" : "<tr class=\"mutants\" hidden><td", html, StringComparison.Ordinal);
    }

    [Fact]
    public void Html_opens_only_files_with_survivors()
    {
        string html = Html(Sample.Report(Sample.Mutant(1, MutantStatus.NoCoverage, file: "a.cs"), Sample.Mutant(2, MutantStatus.Survived, file: "b.cs")));

        Assert.Contains("<details class=\"file\" data-survivors=\"no\">" + Environment.NewLine + "<summary><span class=\"path\">a.cs<", html, StringComparison.Ordinal);
        Assert.Contains("<details class=\"file\" data-survivors=\"yes\" open>" + Environment.NewLine + "<summary><span class=\"path\">b.cs<", html, StringComparison.Ordinal);
    }

    [Fact]
    public void Html_describes_each_mutant()
    {
        static Mutant With(MutantStatus status, Action<Mutant> change)
        {
            Mutant mutant = Sample.Mutant(1, status);
            change(mutant);
            return mutant;
        }

        Assert.Equal("killed", Detail(With(MutantStatus.Killed, _ => { })));
        Assert.Equal("killed by T1 &#183; 1 test", Detail(With(MutantStatus.Killed, m => (m.KillingTest, m.CoveringTests) = ("T1", 1))));
        Assert.Equal("", Detail(With(MutantStatus.Survived, _ => { })));
        Assert.Equal("2 tests", Detail(With(MutantStatus.Survived, m => m.CoveringTests = 2)));
        Assert.Equal("why &#183; 0 tests", Detail(With(MutantStatus.Survived, m => (m.StatusReason, m.CoveringTests) = ("why", 0))));
        Assert.Equal("why", Detail(With(MutantStatus.NoCoverage, m => (m.StatusReason, m.CoveringTests) = ("why", 0))));
        Assert.Equal("static (code that runs once per process)", Detail(With(MutantStatus.Survived, m => m.Static = true)));
        Assert.Equal("why &#183; static (code that runs once per process)", Detail(With(MutantStatus.Survived, m => (m.StatusReason, m.Static) = ("why", true))));
        Assert.Equal("reused from an earlier run", Detail(With(MutantStatus.Survived, m => m.Reused = true)));
        Assert.Equal("why &#183; reused from an earlier run", Detail(With(MutantStatus.Survived, m => (m.StatusReason, m.Reused) = ("why", true))));

        static string Detail(Mutant mutant)
        {
            Match match = MutantDetail().Match(Html(Sample.Report(mutant)));
            Assert.True(match.Success);
            string detail = match.Groups[2].Value;
            Assert.Equal(detail.Length > 0 ? " · " : "", match.Groups[1].Value);
            return detail;
        }
    }

    [GeneratedRegex("<span class=\"mutator\">rel.lt-to-le · line 1(.*?)</span><span class=\"detail\">(.*?)</span></li>")]
    private static partial Regex MutantDetail();

    [Theory]
    [InlineData(0, 80, 60, "danger")]
    [InlineData(0, 40, 30, "good")]
    [InlineData(70, 40, 30, "danger")]
    [InlineData(20, 60, 40, "warning")]
    public void Html_colours_the_gauge_by_the_level_of_the_score_or_the_failure(double breakAt, double high, double low, string level)
    {
        MutationReport report = Sample.Report(Sample.Mutant(1, MutantStatus.Survived), Sample.Mutant(2, MutantStatus.Killed));

        string html = ReportFormats.Html(report, (_, _) => null, new MutationThresholds(high, low, breakAt));

        Assert.Contains($"<span class=\"fill {level}\" style=\"width:50%\"></span>", html, StringComparison.Ordinal);
        Assert.Contains($"<div class=\"tile score {level}\"><span class=\"value\">50.0%</span>", html, StringComparison.Ordinal);
    }

    [Fact]
    public void The_line_on_static_mutants_says_how_many_were_tested_and_ignored()
    {
        static Mutant Static(MutantStatus status, double? milliseconds, string? reason = null, bool reused = false)
        {
            Mutant mutant = Sample.Mutant(1, status);
            (mutant.Static, mutant.TestMilliseconds, mutant.StatusReason, mutant.Reused) = (true, milliseconds, reason, reused);
            return mutant;
        }

        Mutant ordinary = Sample.Mutant(1, MutantStatus.Killed);
        ordinary.TestMilliseconds = 5000;
        Mutant tested = Static(MutantStatus.Killed, 1500), ignored = Static(MutantStatus.Ignored, null, SchedulerOptions.IgnoredStaticReason);
        Mutant reused = Static(MutantStatus.Killed, 5000, reused: true), untested = Static(MutantStatus.Ignored, null, "Not tested: over budget.");

        Assert.Null(ReportFormats.StaticLine([ordinary]));
        Assert.Equal("1 static mutant (code that runs once per process)", ReportFormats.StaticLine([reused]));
        Assert.Equal("1 static mutant (code that runs once per process)", ReportFormats.StaticLine([untested]));
        Assert.Equal("1 static mutant (code that runs once per process): 1 ignored (--ignore-static)", ReportFormats.StaticLine([ignored]));
        Assert.Equal(
            "5 static mutants (code that runs once per process): 2 tested against every test, 3.0 s of test time, 1 ignored (--ignore-static)",
            ReportFormats.StaticLine([ordinary, tested, ignored, tested, reused, untested]));
    }

    [Fact]
    public void Breakdown_leaves_out_the_count_of_an_outcome_that_did_not_occur()
    {
        Assert.Equal("Killed 100.0% (3) · Survived 0% · No coverage 0%", ReportFormats.Breakdown(new MutationScore(3, 0, 0, 0, 0, 0, 0, 0, 0, 0, MutationScore.StopsLeftOut)));
        Assert.Equal("Killed 25.0% (1) · Survived 0% · No coverage 0% · Pending 75.0% (3)", ReportFormats.Breakdown(new MutationScore(1, 0, 0, 0, 0, 0, 0, 0, 3, 0, MutationScore.StopsLeftOut)));
    }

    [Fact]
    public void Runtime_errors_and_ignored_mutants_are_named_when_there_are_any() =>
        Assert.Equal("Timeout 1 · Hit limit 2 · Compile error 3 · Runtime error 4 · Ignored 5", ReportFormats.NotCountedLine(new MutationScore(0, 0, 1, 2, 0, 3, 4, 5, 0, 0, MutationScore.StopsLeftOut)));

    [Fact]
    public void A_run_without_a_score_has_no_verdict()
    {
        Assert.Equal("– no score", ReportFormats.Verdict(null, new MutationThresholds(80, 60, 50)));
        Assert.Equal("n/a", ReportFormats.Percent(null));
    }

    [Fact]
    public void Missing_arguments_are_named()
    {
        MutationReport report = Sample.Report();

        Assert.Throws<ArgumentNullException>("report", () => ReportFormats.Markdown(null!));
        Assert.Throws<ArgumentNullException>("report", () => ReportFormats.Html(null!, null!));
        Assert.Throws<ArgumentNullException>("readSource", () => ReportFormats.Html(report, null!));
        Assert.Throws<ArgumentNullException>("report", () => ReportFormats.ThresholdsFor(null!, MutationThresholds.Default));
        Assert.Throws<ArgumentNullException>("thresholds", () => ReportFormats.Verdict(null, null!));
        Assert.Throws<ArgumentNullException>("thresholds", () => ReportFormats.ThresholdsText(null!));
        Assert.Throws<ArgumentNullException>("mutants", () => ReportFormats.StaticLine(null!));
    }
}
