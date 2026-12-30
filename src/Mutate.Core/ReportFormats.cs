using System.Globalization;
using System.Net;
using System.Text;

namespace MutateNet.Core;

/// <summary>Human-readable renderings of a <see cref="MutationReport"/>: Markdown for pull requests, HTML for browsing.</summary>
public static class ReportFormats
{
    private static readonly CultureInfo s_invariant = CultureInfo.InvariantCulture;

    /// <summary>One mutant whose verdict <c>--audit</c> could not repeat.</summary>
    public static string AuditLine(AuditedMutant mutant)
    {
        ArgumentNullException.ThrowIfNull(mutant);
        return string.Create(s_invariant, $"{mutant.File}:{mutant.Line}  {mutant.Mutator} (mutant {mutant.Id}): {Label(mutant.Status)}{(mutant.Reused ? " from an earlier run" : "")}, but {Label(mutant.AuditStatus)} with every test in a fresh process")
            + (mutant.KillingTest is { } test ? $" ({test})" : "")
            + (mutant.Outcome == AuditOutcome.Unsteady ? ", in one of two runs" : "");
    }

    /// <summary>
    /// A Markdown summary: the score against the thresholds, each outcome as a count and a percentage of the
    /// mutants, what is not counted as a mutant, and every surviving mutant as a table row. Short enough to post as a pull request comment; the full
    /// detail stays in the JSON and HTML reports. <paramref name="thresholds"/> defaults to the report's own.
    /// Without <paramref name="silent"/>, survivors that <c>.editorconfig</c> makes silent have no row.
    /// </summary>
    public static string Markdown(MutationReport report, int maxSurvivors = 50, MutationThresholds? thresholds = null, bool silent = true)
    {
        thresholds = ThresholdsFor(report, thresholds);
        MutationScore score = report.Score;
        var text = new StringBuilder();
        text.AppendLine("## Mutation testing");
        text.AppendLine();
        text.AppendLine(s_invariant, $"**Score {Percent(score.Score)}** {Verdict(score.Score, thresholds)} · covered code {Percent(score.CoveredScore)} · mutate.net {report.ToolVersion}");
        text.AppendLine();
        text.AppendLine(s_invariant, $"Thresholds: {ThresholdsText(thresholds)} · **{(thresholds.Breaks(score.Score) ? "failed" : "passed")}**{UnconfirmedNote(score)}");
        text.AppendLine();
        if (report.Incomplete)
        {
            text.AppendLine(s_invariant, $"**Incomplete run:** {report.IncompleteReason} The score covers only the mutants that were tested.");
            text.AppendLine();
        }

        if (report.Audit is { } audit)
        {
            text.AppendLine(s_invariant, $"**Audit:** {audit.Summary}");
            text.AppendLine();
            foreach (AuditedMutant mutant in audit.Findings)
            {
                text.AppendLine(s_invariant, $"- {AuditLine(mutant)}");
            }

            if (audit.Findings.Any())
            {
                text.AppendLine();
            }
        }

        text.AppendLine("| Outcome | Mutants | % of mutants |");
        text.AppendLine("| --- | ---: | ---: |");
        foreach ((string label, int count, string _) in Outcomes(score))
        {
            text.AppendLine(s_invariant, $"| {label} | {count} | {Share(score, count)} |");
        }

        text.AppendLine(s_invariant, $"| **Total** | **{score.Total}** | {(score.Total == 0 ? "0%" : "100%")} |");
        text.AppendLine();
        text.AppendLine("| Not counted as mutants | |");
        text.AppendLine("| --- | ---: |");
        foreach ((string label, int count, string _) in NotCounted(score))
        {
            text.AppendLine(s_invariant, $"| {label} | {count} |");
        }

        if (report.Coverage is { } coverage)
        {
            text.AppendLine();
            text.AppendLine("| Code coverage | Covered | Total | % |");
            text.AppendLine("| --- | ---: | ---: | ---: |");
            foreach ((string name, CoverageFigure? figure) in coverage.Figures)
            {
                text.AppendLine(figure is null ? $"| {name} | not measured | | |" : string.Create(s_invariant, $"| {name} | {figure.Covered} | {figure.Total} | {Percent(figure.Percent)} |"));
            }

            if (coverage.Note is { } note)
            {
                text.AppendLine();
                text.AppendLine(note);
            }
        }

        int reused = report.Projects.Sum(p => p.Files.Sum(f => f.Mutants.Count(m => m.Reused)));
        if (reused > 0)
        {
            text.AppendLine();
            text.AppendLine(s_invariant, $"{reused} verdicts were reused from an earlier run (result cache or incremental file).");
        }

        if (StaticLine(report.Projects.SelectMany(p => p.Files.SelectMany(f => f.Mutants))) is { } statics)
        {
            text.AppendLine();
            text.AppendLine(statics);
        }

        var survivors = report.Projects
            .SelectMany(p => p.Files.SelectMany(f => f.Mutants.Where(m => m.Status == MutantStatus.Survived && (silent || m.Severity != SurvivorSeverity.Silent)).Select(m => (File: f.Path, Mutant: m))))
            .ToList();
        if (survivors.Count > 0)
        {
            text.AppendLine();
            text.AppendLine(s_invariant, $"### Survived ({survivors.Count})");
            text.AppendLine();
            text.AppendLine("| Location | Change | Mutator | Tests |");
            text.AppendLine("| --- | --- | --- | ---: |");
            foreach ((string file, Mutant mutant) in survivors.Take(maxSurvivors))
            {
                text.AppendLine(s_invariant, $"| `{Cell(file)}:{mutant.Location.StartLine}` | `{Cell(mutant.OriginalText)}` → `{Cell(mutant.ReplacementText)}` | {mutant.MutatorId}{(mutant.Static ? " (static)" : "")}{SeverityNote(mutant)} | {mutant.CoveringTests} |");
            }

            if (survivors.Count > maxSurvivors)
            {
                text.AppendLine();
                text.AppendLine(s_invariant, $"…and {survivors.Count - maxSurvivors} more in the full report.");
            }
        }

        return text.ToString();
    }

    /// <summary>
    /// A single self-contained HTML page: the score, then each file's source with every mutated line marked by
    /// its worst outcome, and the mutants on that line listed beneath it. <paramref name="readSource"/> returns a
    /// file's text by its path in the report (null when it cannot be read; the mutants are then listed alone).
    /// Scores are coloured by <paramref name="thresholds"/> (default: those the report recorded), which are drawn
    /// on a score gauge at the top, and the outcomes are shown as a stacked bar of their share of the mutants.
    /// </summary>
    public static string Html(MutationReport report, Func<ReportProject, string, string?> readSource, MutationThresholds? thresholds = null)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(readSource);
        thresholds = ThresholdsFor(report, thresholds);
        MutationScore score = report.Score;
        var html = new StringBuilder();
        html.AppendLine("<!DOCTYPE html>");
        html.AppendLine("<html lang=\"en\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">");
        html.AppendLine(s_invariant, $"<title>Mutation report · {E(Percent(score.Score))}</title>");
        html.AppendLine("<style>").AppendLine(Stylesheet).AppendLine("</style></head><body>");
        html.AppendLine("<header><h1>Mutation report</h1>");
        html.AppendLine(s_invariant, $"<p class=\"meta\">mutate.net {E(report.ToolVersion)} · {report.StartedAt.ToUniversalTime():yyyy-MM-dd HH:mm} UTC · {(report.EndedAt - report.StartedAt).TotalSeconds:0.0} s</p>");
        if (report.Incomplete)
        {
            html.AppendLine(s_invariant, $"<p class=\"meta\"><b>Incomplete run:</b> {E(report.IncompleteReason)} The score covers only the mutants that were tested.</p>");
        }

        if (report.Audit is { } audit)
        {
            html.AppendLine(s_invariant, $"<p class=\"meta\"><b>Audit:</b> {E(audit.Summary)}</p>");
            if (audit.Findings.Any())
            {
                html.AppendLine("<ul class=\"meta\">");
                foreach (AuditedMutant mutant in audit.Findings)
                {
                    html.AppendLine(s_invariant, $"<li>{E(AuditLine(mutant))}</li>");
                }

                html.AppendLine("</ul>");
            }
        }

        string? level = thresholds.Breaks(score.Score) ? "danger" : thresholds.Classify(score.Score);
        html.AppendLine("<div class=\"tiles\">");
        Tile(html, "Mutation score", Percent(score.Score), Level("score", level), Verdict(score.Score, thresholds));
        Tile(html, "Covered code", Percent(score.CoveredScore), Level("score", thresholds.Classify(score.CoveredScore)), "killed of the mutants a test reaches");
        Tile(html, "Mutants", score.Total.ToString(s_invariant), "total", $"{score.Killed} killed · {(score.Stopped > 0 ? $"{score.Stopped} stopped · " : "")}{score.Survived} survived");
        html.AppendLine("</div>");
        Gauge(html, score.Score, thresholds);
        html.AppendLine(s_invariant, $"<h2 class=\"breakdown\">Outcomes of {score.Total} mutants</h2>");
        Bar(html, score, "bar");
        html.AppendLine("<ul class=\"legend\">");
        foreach ((string label, int count, string css) in Outcomes(score))
        {
            html.AppendLine(s_invariant, $"<li><i class=\"sw {css}\"></i>{E(label)} <b>{E(Share(score, count))}</b> <span class=\"n\">{count}</span></li>");
        }

        html.AppendLine("</ul>");
        html.AppendLine("<h2 class=\"breakdown\">Not counted as mutants</h2><ul class=\"legend\">");
        foreach ((string label, int count, string css) in CommonNotCounted(score))
        {
            html.AppendLine(s_invariant, $"<li><i class=\"sw {css}\"></i>{E(label)} <b>{count}</b></li>");
        }

        html.AppendLine("</ul>");
        if (report.Coverage is { } coverage)
        {
            html.AppendLine("<h2 class=\"breakdown\">Code coverage</h2>");
            if (coverage.Measured)
            {
                html.AppendLine("<div class=\"tiles\">");
                foreach ((string name, CoverageFigure? figure) in coverage.Figures)
                {
                    Tile(html, name, figure is null ? "–" : Percent(figure.Percent), "coverage", figure is null ? "not measured" : string.Create(s_invariant, $"{figure.Covered} of {figure.Total} covered"));
                }

                html.AppendLine("</div>");
            }

            html.AppendLine(s_invariant, $"<p class=\"meta coverage\">What the tests run; the mutation score says what they check.{(coverage.Note is { } note ? " " + E(note) : "")}</p>");
        }

        if (StaticLine(report.Projects.SelectMany(p => p.Files.SelectMany(f => f.Mutants))) is { } statics)
        {
            html.AppendLine(s_invariant, $"<p class=\"meta static-note\">{E(statics)}</p>");
        }

        html.AppendLine("<label class=\"filter\"><input type=\"checkbox\" id=\"only-survivors\"> Show only files with survivors</label></header><main>");

        foreach (ReportProject project in report.Projects)
        {
            html.AppendLine(s_invariant, $"<h2>{E(project.Name)}</h2>");
            CoverageTable(html, project);
            Dictionary<string, ReportFileCoverage> coverageOf = (project.Coverage?.Files ?? []).ToDictionary(f => f.Path, StringComparer.Ordinal);
            foreach (ReportFile file in project.Files)
            {
                MutationScore fileScore = MutationScore.From(file.Mutants, report.Score.ScoringRule);
                bool hasSurvivors = fileScore.Survived > 0;
                html.AppendLine(s_invariant, $"<details class=\"file\" data-survivors=\"{(hasSurvivors ? "yes" : "no")}\"{(hasSurvivors ? " open" : "")}>");
                html.Append(s_invariant, $"<summary><span class=\"path\">{E(file.Path)}</span><span class=\"{Level("fscore", thresholds.Classify(fileScore.Score))}\">{E(Percent(fileScore.Score))}</span>");
                Bar(html, fileScore, "bar mini");
                html.AppendLine(s_invariant, $"<span class=\"counts\">{E(FileCounts(fileScore))}</span></summary>");
                WriteFile(html, file, readSource(project, file.Path), coverageOf.GetValueOrDefault(file.Path));
                html.AppendLine("</details>");
            }
        }

        html.AppendLine("</main><script>").AppendLine(Script).AppendLine("</script></body></html>");
        return html.ToString();
    }

    /// <summary>The thresholds a report is rendered with: the given ones, else those the report recorded, else the defaults.</summary>
    public static MutationThresholds ThresholdsFor(MutationReport report, MutationThresholds? thresholds)
    {
        ArgumentNullException.ThrowIfNull(report);
        return thresholds ?? report.Thresholds?.ToThresholds() ?? MutationThresholds.Default;
    }

    /// <summary>
    /// How a score fares, with a symbol so it reads without colour: ✅ at or above high, ⚠ between low and high,
    /// ❌ below low or below the break threshold.
    /// </summary>
    public static string Verdict(double? score, MutationThresholds thresholds)
    {
        ArgumentNullException.ThrowIfNull(thresholds);
        string symbol = score is null ? "–" : thresholds.Breaks(score) ? "❌" : thresholds.Classify(score) switch
        {
            "good" => "✅",
            "warning" => "⚠",
            _ => "❌",
        };
        return symbol + " " + VerdictText(score, thresholds);
    }

    /// <summary><see cref="Verdict"/> without the symbol.</summary>
    internal static string VerdictText(double? score, MutationThresholds thresholds)
    {
        if (score is null)
        {
            return "no score";
        }

        if (thresholds.Breaks(score))
        {
            return $"below break {Number(thresholds.Break)}%: the run fails";
        }

        return thresholds.Classify(score) switch
        {
            "good" => $"good: at or above high {Number(thresholds.High)}%",
            "warning" => $"warning: between low {Number(thresholds.Low)}% and high {Number(thresholds.High)}%",
            _ => $"bad: below low {Number(thresholds.Low)}%",
        };
    }

    /// <summary>The thresholds as text: "high 80% · low 60% · break off".</summary>
    public static string ThresholdsText(MutationThresholds thresholds)
    {
        ArgumentNullException.ThrowIfNull(thresholds);
        return $"high {Number(thresholds.High)}% · low {Number(thresholds.Low)}% · break {(thresholds.Break > 0 ? Number(thresholds.Break) + "%" : "off")}";
    }

    /// <summary>
    /// The outcomes as shares of the mutants, on one line: "Killed 48.3% (281) · Survived 37.6% (230) · ...".
    /// </summary>
    public static string Breakdown(MutationScore score) =>
        string.Join(" · ", Outcomes(score).Where(o => o.Count > 0 || o.Label is not ("Timeout" or "Hit limit")).Select(o => o.Count == 0 ? $"{o.Label} 0%" : $"{o.Label} {Share(score, o.Count)} ({o.Count.ToString(s_invariant)})"));

    /// <summary>
    /// What is not counted as mutants, on one line: "Compile error 0 · Unconfirmed 1". Unconfirmed stops, runtime errors and
    /// ignored mutants appear only when there are any.
    /// </summary>
    public static string NotCountedLine(MutationScore score) =>
        string.Join(" · ", CommonNotCounted(score).Select(o => $"{o.Label} {o.Count.ToString(s_invariant)}"));

    /// <summary>
    /// What stands beside the verdict on the thresholds, so that a pass does not hide the stops without a clear answer: " (2 unconfirmed
    /// mutants are not in the score)"; empty without any.
    /// </summary>
    public static string UnconfirmedNote(MutationScore score) => score.Unconfirmed switch
    {
        0 => "",
        1 => " (1 unconfirmed mutant is not in the score)",
        int count => string.Create(s_invariant, $" ({count} unconfirmed mutants are not in the score)"),
    };

    /// <summary>The second look at the mutants that a limit had stopped, in one line.</summary>
    public static string SecondLookLine(SecondLookResult look)
    {
        ArgumentNullException.ThrowIfNull(look);
        string[] ends = [.. new[] { (look.Confirmed, "confirmed"), (look.Killed, "killed"), (look.Survived, "survived"), (look.Unconfirmed, "unconfirmed") }
            .Where(e => e.Item1 > 0).Select(e => string.Create(s_invariant, $"{e.Item1} {e.Item2}"))];
        return string.Create(s_invariant, $"{look.Looked} {(look.Looked == 1 ? "mutant" : "mutants")} stopped by a limit had a second look in {look.Time.TotalSeconds:0.0} s: {string.Join(", ", ends)}");
    }

    /// <summary>The counts that add up to the total, by their names in the JSON and TOON reports.</summary>
    public static IEnumerable<(string Name, int Count)> CountFields(MutationScore score) =>
        [("killed", score.Killed), .. StopFields(score, counted: true), ("survived", score.Survived), ("noCoverage", score.NoCoverage), ("pending", score.Pending)];

    /// <summary>The counts outside the total, by the same names.</summary>
    public static IEnumerable<(string Name, int Count)> NotCountedFields(MutationScore score) =>
        [.. StopFields(score, counted: false), ("unconfirmed", score.Unconfirmed), ("compileError", score.CompileError), ("runtimeError", score.RuntimeError), ("ignored", score.Ignored)];

    private static (string Name, int Count)[] StopFields(MutationScore score, bool counted) =>
        counted == score.ScoringRule >= MutationScore.StopsCount ? [("timeout", score.Timeout), ("hitLimit", score.HitLimit)] : [];

    /// <summary>
    /// One line on the static mutants (<see cref="Mutant.Static"/>): how many there are, how many were tested and in
    /// how much test time, and how many were ignored. Null when there are none.
    /// </summary>
    public static string? StaticLine(IEnumerable<Mutant> mutants)
    {
        ArgumentNullException.ThrowIfNull(mutants);
        int total = 0, ignored = 0, tested = 0;
        double milliseconds = 0;
        foreach (Mutant mutant in mutants)
        {
            if (!mutant.Static)
            {
                continue;
            }

            total++;
            if (mutant.Status == MutantStatus.Ignored && mutant.StatusReason == SchedulerOptions.IgnoredStaticReason)
            {
                ignored++;
            }
            else if (mutant.TestMilliseconds is { } ms && !mutant.Reused)
            {
                tested++;
                milliseconds += ms;
            }
        }

        if (total == 0)
        {
            return null;
        }

        string detail = string.Join(", ", new[]
        {
            tested > 0 ? string.Create(s_invariant, $"{tested} tested against every test, {milliseconds / 1000:0.0} s of test time") : null,
            ignored > 0 ? string.Create(s_invariant, $"{ignored} ignored (--ignore-static)") : null,
        }.OfType<string>());
        return string.Create(s_invariant, $"{total} static {(total == 1 ? "mutant" : "mutants")} (code that runs once per process){(detail.Length > 0 ? ": " + detail : "")}");
    }

    internal static IEnumerable<(string Label, int Count, string Css)> Outcomes(MutationScore score)
    {
        yield return ("Killed", score.Killed, "killed");
        foreach ((string, int, string) stop in Stops(score, counted: true))
        {
            yield return stop;
        }

        yield return ("Survived", score.Survived, "survived");
        yield return ("No coverage", score.NoCoverage, "nocoverage");
        if (score.Pending > 0)
        {
            yield return ("Pending", score.Pending, "pending");
        }
    }

    /// <summary>The outcomes outside the total and the score.</summary>
    private static IEnumerable<(string Label, int Count, string Css)> NotCounted(MutationScore score)
    {
        foreach ((string, int, string) stop in Stops(score, counted: false))
        {
            yield return stop;
        }

        yield return ("Unconfirmed", score.Unconfirmed, "unconfirmed");
        yield return ("Compile error", score.CompileError, "compile");
        yield return ("Runtime error", score.RuntimeError, "runtime");
        yield return ("Ignored", score.Ignored, "ignored");
    }

    /// <summary>Timeouts and hit limits, on the side of the score where the report's rule has them.</summary>
    private static (string Label, int Count, string Css)[] Stops(MutationScore score, bool counted) =>
        counted == score.ScoringRule >= MutationScore.StopsCount ? [("Timeout", score.Timeout, "timeout"), ("Hit limit", score.HitLimit, "hitlimit")] : [];

    /// <summary><see cref="NotCounted"/> without the rare ones that did not occur.</summary>
    private static IEnumerable<(string Label, int Count, string Css)> CommonNotCounted(MutationScore score) =>
        NotCounted(score).Where(o => o.Count > 0 || o.Css is "timeout" or "hitlimit" or "compile");

    private static string FileCounts(MutationScore score) =>
        string.Join(" · ", Outcomes(score).Where(o => o.Count > 0 || o.Css is "killed" or "survived").Select(o => $"{o.Count} {o.Label.ToLowerInvariant()} ({Share(score, o.Count)})"))
        + $" · {score.Total} total"
        + string.Concat(NotCounted(score).Where(o => o.Count > 0).Select((o, i) => $"{(i == 0 ? " · not counted: " : ", ")}{o.Count} {o.Label.ToLowerInvariant()}"));

    /// <summary>A stacked bar of the outcomes, each segment as wide as its share of the mutants.</summary>
    private static void Bar(StringBuilder html, MutationScore score, string css)
    {
        var label = string.Join(", ", Outcomes(score).Where(o => o.Count > 0).Select(o => $"{o.Label} {Share(score, o.Count)} ({o.Count})"));
        html.Append(s_invariant, $"<span class=\"{css}\" role=\"img\" aria-label=\"{E(label)}\">");
        foreach ((string name, int count, string kind) in Outcomes(score))
        {
            if (count > 0)
            {
                html.Append(s_invariant, $"<span class=\"seg {kind}\" style=\"flex-grow:{count}\" title=\"{E($"{name}: {count} ({Share(score, count)})")}\"></span>");
            }
        }

        html.AppendLine("</span>");
    }

    /// <summary>The mutation score on a 0 to 100 track, coloured by its level, with the thresholds marked on it.</summary>
    private static void Gauge(StringBuilder html, double? score, MutationThresholds thresholds)
    {
        bool passed = !thresholds.Breaks(score);
        html.AppendLine(s_invariant, $"<div class=\"gauge-row\"><div class=\"gauge\" role=\"img\" aria-label=\"{E($"Mutation score {Percent(score)} against thresholds {ThresholdsText(thresholds)}")}\">");
        html.AppendLine("<span class=\"band danger\" style=\"left:0;width:" + Number(thresholds.Low) + "%\"></span>"
            + "<span class=\"band warning\" style=\"left:" + Number(thresholds.Low) + "%;width:" + Number(thresholds.High - thresholds.Low) + "%\"></span>"
            + "<span class=\"band good\" style=\"left:" + Number(thresholds.High) + "%;width:" + Number(100 - thresholds.High) + "%\"></span>");
        if (score is { } value)
        {
            html.AppendLine(s_invariant, $"<span class=\"fill {(passed ? thresholds.Classify(value) : "danger")}\" style=\"width:{Number(value)}%\"></span>");
        }

        html.AppendLine(s_invariant, $"<span class=\"tick\" style=\"left:{Number(thresholds.Low)}%\"><span class=\"tl below\">low {Number(thresholds.Low)}%</span></span>");
        html.AppendLine(s_invariant, $"<span class=\"tick\" style=\"left:{Number(thresholds.High)}%\"><span class=\"tl below\">high {Number(thresholds.High)}%</span></span>");
        if (thresholds.Break > 0)
        {
            html.AppendLine(s_invariant, $"<span class=\"tick break\" style=\"left:{Number(thresholds.Break)}%\"><span class=\"tl above\">break {Number(thresholds.Break)}%</span></span>");
        }

        html.AppendLine("</div>");
        html.AppendLine(s_invariant, $"<p class=\"thresholds\">Thresholds: {E(ThresholdsText(thresholds))} <span class=\"pill {(passed ? "pass" : "fail")}\">{(passed ? "✅ passed" : "❌ failed: below break")}</span></p></div>");
    }

    internal static string Share(MutationScore score, int count) =>
        count == 0 ? "0%" : score.PercentOfTotal(count).ToString("0.0", s_invariant) + "%";

    internal static string Number(double value) => value.ToString("0.##", s_invariant);

    /// <summary>Every file's code coverage, those without mutants too, worst first.</summary>
    private static void CoverageTable(StringBuilder html, ReportProject project)
    {
        if (project.Coverage is not { Files: { Count: > 0 } files } coverage)
        {
            return;
        }

        html.AppendLine(s_invariant, $"<details class=\"file\"><summary><span class=\"path\">Code coverage</span><span class=\"counts\">{E(coverage.Text())}</span></summary><div class=\"scroll\"><table class=\"coverage\">");
        html.AppendLine("<thead><tr><th>File</th><th>Lines</th><th>Branches</th><th>Methods</th><th>Lines not covered</th></tr></thead><tbody>");
        foreach (ReportFileCoverage file in files.OrderBy(f => f.Lines?.Percent ?? 100).ThenBy(f => f.Path, StringComparer.Ordinal))
        {
            html.AppendLine(s_invariant, $"<tr><td>{E(file.Path)}</td><td>{E(ReportCoverage.Describe(file.Lines))}</td><td>{E(ReportCoverage.Describe(file.Branches))}</td><td>{E(ReportCoverage.Describe(file.Methods))}</td><td class=\"lines\">{E(string.Join(", ", file.UncoveredLines))}</td></tr>");
        }

        html.AppendLine("</tbody></table></div></details>");
    }

    private static void WriteFile(StringBuilder html, ReportFile file, string? source, ReportFileCoverage? coverage)
    {
        IReadOnlySet<int> uncovered = ReportFileCoverage.Expand(coverage?.UncoveredLines ?? []);
        IReadOnlySet<int> partly = ReportFileCoverage.Expand(coverage?.PartlyCoveredLines ?? []);
        string Number(int line) => uncovered.Contains(line) ? $"<td class=\"n uncovered\" title=\"No test runs this line\">{line.ToString(s_invariant)}</td>"
            : partly.Contains(line) ? $"<td class=\"n partly\" title=\"The tests do not run every branch or lambda of this line\">{line.ToString(s_invariant)}</td>"
            : $"<td class=\"n\">{line.ToString(s_invariant)}</td>";

        var byLine = file.Mutants.GroupBy(m => m.Location.StartLine).ToDictionary(g => g.Key, g => g.ToList());
        if (source is null)
        {
            html.AppendLine("<p class=\"missing\">Source not available; mutants only.</p><table class=\"code\">");
            foreach (var (line, mutants) in byLine.OrderBy(kv => kv.Key))
            {
                WriteMutants(html, line, mutants);
            }

            html.AppendLine("</table>");
            return;
        }

        string[] lines = source.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        html.AppendLine("<table class=\"code\">");
        for (int i = 0; i < lines.Length; i++)
        {
            int number = i + 1;
            if (byLine.TryGetValue(number, out List<Mutant>? mutants))
            {
                string worst = Css(Worst(mutants));
                html.AppendLine(s_invariant, $"<tr class=\"line {worst}\">{Number(number)}<td class=\"b\"><button class=\"badge {worst}\" aria-expanded=\"{(worst == "survived" ? "true" : "false")}\" aria-label=\"{mutants.Count} mutants on line {number}\">{mutants.Count}</button></td><td class=\"src\">{E(lines[i])}</td></tr>");
                WriteMutants(html, number, mutants, hidden: worst != "survived");
            }
            else
            {
                html.AppendLine(s_invariant, $"<tr class=\"line\">{Number(number)}<td class=\"b\"></td><td class=\"src\">{E(lines[i])}</td></tr>");
            }
        }

        html.AppendLine("</table>");
    }

    /// <summary>What to write after a survivor whose severity is not the default.</summary>
    public static string SeverityNote(Mutant mutant)
    {
        ArgumentNullException.ThrowIfNull(mutant);
        return mutant.Severity is { } severity ? $" [{severity.ToString().ToLowerInvariant()}]" : "";
    }

    private static void WriteMutants(StringBuilder html, int line, List<Mutant> mutants, bool hidden = false)
    {
        html.AppendLine(s_invariant, $"<tr class=\"mutants\"{(hidden ? " hidden" : "")}><td class=\"n\"></td><td class=\"b\"></td><td><ul>");
        foreach (Mutant mutant in mutants.OrderBy(m => m.Location.StartColumn).ThenBy(m => m.Id))
        {
            string detail = mutant.Status switch
            {
                MutantStatus.Killed => mutant.KillingTest is { } test ? "killed by " + test : "killed",
                _ => mutant.StatusReason ?? "",
            };
            if (mutant.CoveringTests is { } covering && mutant.Status is not MutantStatus.NoCoverage)
            {
                detail += (detail.Length > 0 ? " · " : "") + covering.ToString(s_invariant) + (covering == 1 ? " test" : " tests");
            }

            if (mutant.Static)
            {
                detail += (detail.Length > 0 ? " · " : "") + "static (code that runs once per process)";
            }

            if (mutant.Severity is { } severity)
            {
                detail += (detail.Length > 0 ? " · " : "") + $"{severity.ToString().ToLowerInvariant()} in .editorconfig";
            }

            if (mutant.Reused)
            {
                detail += (detail.Length > 0 ? " · " : "") + "reused from an earlier run";
            }

            html.AppendLine(s_invariant, $"<li><span class=\"status {Css(mutant.Status)}\">{E(Label(mutant.Status))}</span> <code>{E(mutant.OriginalText)}</code> → <code>{E(mutant.ReplacementText)}</code> <span class=\"mutator\">{E(mutant.MutatorId)} · line {line}{(detail.Length > 0 ? " · " : "")}</span><span class=\"detail\">{E(detail)}</span></li>");
        }

        html.AppendLine("</ul></td></tr>");
    }

    private static MutantStatus Worst(List<Mutant> mutants) =>
        mutants.MinBy(m => Rank(m.Status))!.Status;

    private static int Rank(MutantStatus status) => status switch
    {
        MutantStatus.Survived => 0,
        MutantStatus.NoCoverage => 1,
        MutantStatus.RuntimeError => 2,
        MutantStatus.Timeout => 3,
        MutantStatus.HitLimit => 4,
        MutantStatus.Unconfirmed => 5,
        MutantStatus.Killed => 6,
        _ => 7,
    };

    private static string Css(MutantStatus status) => status switch
    {
        MutantStatus.Killed => "killed",
        MutantStatus.Survived => "survived",
        MutantStatus.Timeout => "timeout",
        MutantStatus.HitLimit => "hitlimit",
        MutantStatus.NoCoverage => "nocoverage",
        _ => "other",
    };

    internal static string Label(MutantStatus status) => status switch
    {
        MutantStatus.HitLimit => "Hit limit",
        MutantStatus.NoCoverage => "No coverage",
        MutantStatus.CompileError => "Compile error",
        MutantStatus.RuntimeError => "Runtime error",
        _ => status.ToString(),
    };

    private static void Tile(StringBuilder html, string label, string value, string kind, string note) =>
        html.AppendLine(s_invariant, $"<div class=\"tile {kind}\"><span class=\"value\">{E(value)}</span><span class=\"label\">{E(label)}</span><span class=\"note\">{E(note)}</span></div>");

    private static string Level(string kind, string? level) => level is null ? kind : kind + " " + level;

    internal static string Percent(double? value) => value is null ? "n/a" : value.Value.ToString("0.0", s_invariant) + "%";

    private static string Cell(string text) => text.Replace("|", "\\|", StringComparison.Ordinal).Replace("`", "'", StringComparison.Ordinal).ReplaceLineEndings(" ");

    private static string? E(string? text) => WebUtility.HtmlEncode(text);

    private const string Stylesheet = """
        :root { color-scheme: light dark; --bg: #fbfbfa; --fg: #1f2328; --muted: #656d76; --line: #e4e4e0; --panel: #ffffff;
          --killed: #1a7f37; --survived: #cf222e; --timeout: #9a6700; --hitlimit: #0e7490; --nocoverage: #6e7781; --other: #8250df; --compile: #bc4c00; --pending: #afb8c1;
          --killed-bg: #dafbe1; --survived-bg: #ffebe9; --timeout-bg: #fff8c5; --hitlimit-bg: #dff6fb; --nocoverage-bg: #eaeef2; --other-bg: #fbefff; }
        @media (prefers-color-scheme: dark) { :root { --bg: #0d1117; --fg: #e6edf3; --muted: #8d96a0; --line: #30363d; --panel: #161b22;
          --killed: #3fb950; --survived: #f85149; --timeout: #d29922; --hitlimit: #39c5cf; --nocoverage: #8b949e; --other: #bc8cff; --compile: #f0883e; --pending: #484f58;
          --killed-bg: #12261a; --survived-bg: #2d1416; --timeout-bg: #2b2111; --hitlimit-bg: #0f2a30; --nocoverage-bg: #21262d; --other-bg: #241a33; } }
        * { box-sizing: border-box; }
        body { margin: 0; background: var(--bg); color: var(--fg); font: 15px/1.5 system-ui, -apple-system, "Segoe UI", sans-serif; }
        header, main { max-width: 1100px; margin: 0 auto; padding: 24px; }
        header { padding-bottom: 8px; }
        h1 { font-size: 24px; margin: 0 0 4px; } h2 { font-size: 18px; margin: 24px 0 8px; }
        .meta { color: var(--muted); margin: 0 0 16px; }
        .tiles { display: grid; grid-template-columns: repeat(auto-fit, minmax(120px, 1fr)); gap: 8px; }
        .tile { background: var(--panel); border: 1px solid var(--line); border-radius: 8px; padding: 10px 12px; display: flex; flex-direction: column; }
        .tile .value { font-size: 22px; font-weight: 600; font-variant-numeric: tabular-nums; }
        .tile .label { color: var(--fg); font-size: 13px; font-weight: 600; }
        .tile .note { color: var(--muted); font-size: 12px; }
        .gauge-row { margin: 28px 0 8px; }
        .gauge { position: relative; height: 14px; border-radius: 4px; background: var(--panel); border: 1px solid var(--line); margin: 18px 0 22px; }
        .gauge .band { position: absolute; top: 0; bottom: 0; opacity: .16; }
        .gauge .band.danger { background: var(--survived); border-radius: 3px 0 0 3px; } .gauge .band.warning { background: var(--timeout); }
        .gauge .band.good { background: var(--killed); border-radius: 0 3px 3px 0; }
        .gauge .fill { position: absolute; left: 0; top: 3px; bottom: 3px; border-radius: 0 4px 4px 0; }
        .gauge .fill.good { background: var(--killed); } .gauge .fill.warning { background: var(--timeout); } .gauge .fill.danger { background: var(--survived); }
        .gauge .tick { position: absolute; top: -4px; bottom: -4px; width: 2px; margin-left: -1px; background: var(--fg); }
        .gauge .tick.break { background: var(--survived); }
        .gauge .tl { position: absolute; left: 50%; transform: translateX(-50%); white-space: nowrap; font-size: 12px; color: var(--muted); }
        .gauge .tl.below { top: 22px; } .gauge .tl.above { bottom: 22px; } .gauge .tick.break .tl { color: var(--survived); }
        .thresholds { margin: 0; color: var(--muted); font-size: 14px; }
        .pill { display: inline-block; margin-left: 6px; padding: 0 8px; border-radius: 10px; font-weight: 600; font-size: 13px; }
        .pill.pass { background: var(--killed-bg); color: var(--killed); } .pill.fail { background: var(--survived-bg); color: var(--survived); }
        h2.breakdown { font-size: 15px; margin: 20px 0 8px; }
        .bar { display: flex; gap: 2px; height: 18px; border-radius: 4px; overflow: hidden; }
        .bar.mini { width: 140px; height: 10px; align-self: center; border-radius: 3px; }
        .seg { flex-basis: 0; min-width: 2px; background: var(--nocoverage); }
        .seg.killed, .sw.killed { background: var(--killed); } .seg.survived, .sw.survived { background: var(--survived); }
        .sw.timeout { background: var(--timeout); } .sw.hitlimit { background: var(--hitlimit); } .seg.nocoverage, .sw.nocoverage { background: var(--nocoverage); }
        .sw.runtime, .sw.unconfirmed { background: var(--other); } .sw.compile { background: var(--compile); }
        .sw.ignored { background: repeating-linear-gradient(135deg, var(--nocoverage) 0 3px, transparent 3px 6px); }
        .seg.pending, .sw.pending { background: var(--pending); }
        .legend { list-style: none; display: flex; flex-wrap: wrap; gap: 6px 18px; margin: 8px 0 0; padding: 0; font-size: 14px; }
        .legend li { display: flex; align-items: center; gap: 6px; } .legend b { font-variant-numeric: tabular-nums; }
        .legend .n { color: var(--muted); font-variant-numeric: tabular-nums; }
        .sw { display: inline-block; width: 12px; height: 12px; border-radius: 3px; }
        .tile.killed .value { color: var(--killed); } .tile.survived .value { color: var(--survived); }
        .tile.nocoverage .value { color: var(--nocoverage); }
        .score.good .value, .fscore.good { color: var(--killed); } .score.warning .value, .fscore.warning { color: var(--timeout); }
        .score.danger .value, .fscore.danger { color: var(--survived); }
        .filter { display: inline-block; margin-top: 12px; color: var(--muted); font-size: 14px; }
        details.file { background: var(--panel); border: 1px solid var(--line); border-radius: 8px; margin: 8px 0; overflow: hidden; }
        summary { cursor: pointer; padding: 10px 14px; display: flex; gap: 12px; align-items: center; flex-wrap: wrap; }
        summary .path { font-family: ui-monospace, "Cascadia Code", Consolas, monospace; font-weight: 600; }
        summary .fscore { font-variant-numeric: tabular-nums; } summary .counts { color: var(--muted); font-size: 13px; }
        table.code { width: 100%; border-collapse: collapse; font: 13px/1.55 ui-monospace, "Cascadia Code", Consolas, monospace; border-top: 1px solid var(--line); }
        td.n { width: 1%; padding: 0 10px; text-align: right; color: var(--muted); user-select: none; vertical-align: top; }
        p.meta.coverage { margin-top: 8px; }
        td.n.uncovered { box-shadow: inset 3px 0 var(--survived); } td.n.partly { box-shadow: inset 3px 0 var(--timeout); }
        .scroll { overflow-x: auto; } table.coverage { width: 100%; border-collapse: collapse; font-size: 13px; border-top: 1px solid var(--line); }
        table.coverage th, table.coverage td { padding: 4px 12px; text-align: right; white-space: nowrap; font-variant-numeric: tabular-nums; vertical-align: top; }
        table.coverage th { color: var(--muted); font-weight: 600; } table.coverage th:first-child, table.coverage td:first-child, table.coverage th:last-child, table.coverage td:last-child { text-align: left; }
        table.coverage .lines { white-space: normal; color: var(--muted); }
        td.src { white-space: pre; padding-right: 12px; }
        tr.line.killed td.src { background: var(--killed-bg); } tr.line.survived td.src { background: var(--survived-bg); }
        tr.line.timeout td.src { background: var(--timeout-bg); } tr.line.hitlimit td.src { background: var(--hitlimit-bg); } tr.line.nocoverage td.src { background: var(--nocoverage-bg); }
        tr.line.other td.src { background: var(--other-bg); }
        td.b { width: 1%; padding: 0 6px 0 0; vertical-align: top; }
        td.src, code { font-variant-ligatures: none; }
        .badge { font: inherit; font-size: 11px; min-width: 20px; border: 0; border-radius: 10px; color: #fff; cursor: pointer; padding: 0 6px; }
        .badge.killed { background: var(--killed); } .badge.survived { background: var(--survived); } .badge.timeout { background: var(--timeout); }
        .badge.hitlimit { background: var(--hitlimit); }
        .badge.nocoverage { background: var(--nocoverage); } .badge.other { background: var(--other); }
        tr.mutants ul { list-style: none; margin: 4px 0 8px; padding: 0; font-family: system-ui, -apple-system, "Segoe UI", sans-serif; font-size: 13px; }
        tr.mutants li { padding: 2px 0; }
        .status { display: inline-block; min-width: 92px; font-weight: 600; }
        .status.killed { color: var(--killed); } .status.survived { color: var(--survived); } .status.timeout { color: var(--timeout); }
        .status.hitlimit { color: var(--hitlimit); }
        .status.nocoverage { color: var(--nocoverage); } .status.other { color: var(--other); }
        code { font-family: ui-monospace, "Cascadia Code", Consolas, monospace; background: var(--bg); border: 1px solid var(--line); border-radius: 4px; padding: 0 4px; }
        .mutator, .detail { color: var(--muted); }
        .missing { color: var(--muted); padding: 0 14px; }
        """;

    private const string Script = """
        document.querySelectorAll('.badge').forEach(b => b.addEventListener('click', () => {
          const row = b.closest('tr').nextElementSibling;
          const open = row.hidden;
          row.hidden = !open;
          b.setAttribute('aria-expanded', String(open));
        }));
        document.getElementById('only-survivors').addEventListener('change', e => {
          document.querySelectorAll('details.file').forEach(d => {
            d.hidden = e.target.checked && d.dataset.survivors !== 'yes';
          });
        });
        """;
}
