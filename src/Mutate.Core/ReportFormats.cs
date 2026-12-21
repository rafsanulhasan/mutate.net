using System.Globalization;
using System.Net;
using System.Text;

namespace MutateNet.Core;

/// <summary>Human-readable renderings of a <see cref="MutationReport"/>: Markdown for pull requests, HTML for browsing.</summary>
public static class ReportFormats
{
    private static readonly CultureInfo s_invariant = CultureInfo.InvariantCulture;

    /// <summary>
    /// A Markdown summary: score, counts, and every surviving mutant as a table row. Short enough to post as a
    /// pull request comment; the full detail stays in the JSON and HTML reports.
    /// </summary>
    public static string Markdown(MutationReport report, int maxSurvivors = 50)
    {
        ArgumentNullException.ThrowIfNull(report);
        MutationScore score = report.Score;
        var text = new StringBuilder();
        text.AppendLine("## Mutation testing");
        text.AppendLine();
        text.AppendLine(s_invariant, $"**Score {Percent(score.Score)}** (covered code {Percent(score.CoveredScore)}) · mutate.net {report.ToolVersion}");
        text.AppendLine();
        text.AppendLine("| Killed | Survived | Timeout | No coverage | Runtime error | Compile error | Ignored | Total |");
        text.AppendLine("| ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |");
        text.AppendLine(s_invariant, $"| {score.Killed} | {score.Survived} | {score.Timeout} | {score.NoCoverage} | {score.RuntimeError} | {score.CompileError} | {score.Ignored} | {score.Total} |");
        int reused = report.Projects.Sum(p => p.Files.Sum(f => f.Mutants.Count(m => m.Reused)));
        if (reused > 0)
        {
            text.AppendLine();
            text.AppendLine(s_invariant, $"{reused} of {score.Total} verdicts were reused from an earlier run (result cache or incremental file).");
        }

        var survivors = report.Projects
            .SelectMany(p => p.Files.SelectMany(f => f.Mutants.Where(m => m.Status == MutantStatus.Survived).Select(m => (File: f.Path, Mutant: m))))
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
                text.AppendLine(s_invariant, $"| `{Cell(file)}:{mutant.Location.StartLine}` | `{Cell(mutant.OriginalText)}` → `{Cell(mutant.ReplacementText)}` | {mutant.MutatorId} | {mutant.CoveringTests?.ToString(s_invariant) ?? ""} |");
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
    /// Scores are coloured by <paramref name="thresholds"/> (default: high 80, low 60).
    /// </summary>
    public static string Html(MutationReport report, Func<ReportProject, string, string?> readSource, MutationThresholds? thresholds = null)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(readSource);
        thresholds ??= MutationThresholds.Default;
        MutationScore score = report.Score;
        var html = new StringBuilder();
        html.AppendLine("<!DOCTYPE html>");
        html.AppendLine("<html lang=\"en\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">");
        html.AppendLine(s_invariant, $"<title>Mutation report · {E(Percent(score.Score))}</title>");
        html.AppendLine("<style>").AppendLine(Stylesheet).AppendLine("</style></head><body>");
        html.AppendLine("<header><h1>Mutation report</h1>");
        html.AppendLine(s_invariant, $"<p class=\"meta\">mutate.net {E(report.ToolVersion)} · {report.StartedAt.ToString("yyyy-MM-dd HH:mm", s_invariant)} UTC · {(report.EndedAt - report.StartedAt).TotalSeconds:0.0} s</p>");
        html.AppendLine("<div class=\"tiles\">");
        Tile(html, "Score", Percent(score.Score), Level("score", thresholds.Classify(score.Score)));
        Tile(html, "Covered code", Percent(score.CoveredScore), Level("score", thresholds.Classify(score.CoveredScore)));
        Tile(html, "Killed", score.Killed, "killed");
        Tile(html, "Survived", score.Survived, "survived");
        Tile(html, "Timeout", score.Timeout, "timeout");
        Tile(html, "No coverage", score.NoCoverage, "nocoverage");
        Tile(html, "Other", score.RuntimeError + score.CompileError + score.Ignored + score.Pending, "other");
        html.AppendLine("</div>");
        html.AppendLine("<label class=\"filter\"><input type=\"checkbox\" id=\"only-survivors\"> Show only files with survivors</label></header><main>");

        foreach (ReportProject project in report.Projects)
        {
            html.AppendLine(s_invariant, $"<h2>{E(project.Name)}</h2>");
            foreach (ReportFile file in project.Files)
            {
                MutationScore fileScore = MutationScore.From(file.Mutants);
                bool hasSurvivors = fileScore.Survived > 0;
                html.AppendLine(s_invariant, $"<details class=\"file\" data-survivors=\"{(hasSurvivors ? "yes" : "no")}\"{(hasSurvivors ? " open" : "")}>");
                html.AppendLine(s_invariant, $"<summary><span class=\"path\">{E(file.Path)}</span><span class=\"{Level("fscore", thresholds.Classify(fileScore.Score))}\">{E(Percent(fileScore.Score))}</span><span class=\"counts\">{fileScore.Killed} killed · {fileScore.Survived} survived · {fileScore.NoCoverage} no coverage · {file.Mutants.Count} total</span></summary>");
                WriteFile(html, file, readSource(project, file.Path));
                html.AppendLine("</details>");
            }
        }

        html.AppendLine("</main><script>").AppendLine(Script).AppendLine("</script></body></html>");
        return html.ToString();
    }

    private static void WriteFile(StringBuilder html, ReportFile file, string? source)
    {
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
                html.AppendLine(s_invariant, $"<tr class=\"line {worst}\"><td class=\"n\">{number}</td><td class=\"b\"><button class=\"badge {worst}\" aria-expanded=\"{(worst == "survived" ? "true" : "false")}\" aria-label=\"{mutants.Count} mutants on line {number}\">{mutants.Count}</button></td><td class=\"src\">{E(lines[i])}</td></tr>");
                WriteMutants(html, number, mutants, hidden: worst != "survived");
            }
            else
            {
                html.AppendLine(s_invariant, $"<tr class=\"line\"><td class=\"n\">{number}</td><td class=\"b\"></td><td class=\"src\">{E(lines[i])}</td></tr>");
            }
        }

        html.AppendLine("</table>");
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

            if (mutant.Reused)
            {
                detail += (detail.Length > 0 ? " · " : "") + "reused from an earlier run";
            }

            html.AppendLine(s_invariant, $"<li><span class=\"status {Css(mutant.Status)}\">{E(Label(mutant.Status))}</span> <code>{E(mutant.OriginalText)}</code> → <code>{E(mutant.ReplacementText)}</code> <span class=\"mutator\">{E(mutant.MutatorId)} · line {line}{(detail.Length > 0 ? " · " : "")}</span><span class=\"detail\">{E(detail)}</span></li>");
        }

        html.AppendLine("</ul></td></tr>");
    }

    private static MutantStatus Worst(List<Mutant> mutants) =>
        mutants.Select(m => m.Status).OrderBy(Rank).First();

    private static int Rank(MutantStatus status) => status switch
    {
        MutantStatus.Survived => 0,
        MutantStatus.NoCoverage => 1,
        MutantStatus.RuntimeError => 2,
        MutantStatus.Timeout => 3,
        MutantStatus.Killed => 4,
        _ => 5,
    };

    private static string Css(MutantStatus status) => status switch
    {
        MutantStatus.Killed => "killed",
        MutantStatus.Survived => "survived",
        MutantStatus.Timeout => "timeout",
        MutantStatus.NoCoverage => "nocoverage",
        _ => "other",
    };

    private static string Label(MutantStatus status) => status switch
    {
        MutantStatus.NoCoverage => "No coverage",
        MutantStatus.CompileError => "Compile error",
        MutantStatus.RuntimeError => "Runtime error",
        _ => status.ToString(),
    };

    private static void Tile(StringBuilder html, string label, object value, string kind) =>
        html.AppendLine(s_invariant, $"<div class=\"tile {kind}\"><span class=\"value\">{E(Convert.ToString(value, s_invariant) ?? "")}</span><span class=\"label\">{E(label)}</span></div>");

    private static string Level(string kind, string? level) => level is null ? kind : kind + " " + level;

    private static string Percent(double? value) => value is null ? "n/a" : value.Value.ToString("0.0", s_invariant) + "%";

    private static string Cell(string text) => text.Replace("|", "\\|", StringComparison.Ordinal).Replace("`", "'", StringComparison.Ordinal).ReplaceLineEndings(" ");

    private static string E(string text) => WebUtility.HtmlEncode(text);

    private const string Stylesheet = """
        :root { color-scheme: light dark; --bg: #fbfbfa; --fg: #1f2328; --muted: #656d76; --line: #e4e4e0; --panel: #ffffff;
          --killed: #1a7f37; --survived: #cf222e; --timeout: #9a6700; --nocoverage: #6e7781; --other: #8250df;
          --killed-bg: #dafbe1; --survived-bg: #ffebe9; --timeout-bg: #fff8c5; --nocoverage-bg: #eaeef2; --other-bg: #fbefff; }
        @media (prefers-color-scheme: dark) { :root { --bg: #0d1117; --fg: #e6edf3; --muted: #8d96a0; --line: #30363d; --panel: #161b22;
          --killed: #3fb950; --survived: #f85149; --timeout: #d29922; --nocoverage: #8b949e; --other: #bc8cff;
          --killed-bg: #12261a; --survived-bg: #2d1416; --timeout-bg: #2b2111; --nocoverage-bg: #21262d; --other-bg: #241a33; } }
        * { box-sizing: border-box; }
        body { margin: 0; background: var(--bg); color: var(--fg); font: 15px/1.5 system-ui, -apple-system, "Segoe UI", sans-serif; }
        header, main { max-width: 1100px; margin: 0 auto; padding: 24px; }
        header { padding-bottom: 8px; }
        h1 { font-size: 24px; margin: 0 0 4px; } h2 { font-size: 18px; margin: 24px 0 8px; }
        .meta { color: var(--muted); margin: 0 0 16px; }
        .tiles { display: grid; grid-template-columns: repeat(auto-fit, minmax(120px, 1fr)); gap: 8px; }
        .tile { background: var(--panel); border: 1px solid var(--line); border-radius: 8px; padding: 10px 12px; display: flex; flex-direction: column; }
        .tile .value { font-size: 22px; font-weight: 600; font-variant-numeric: tabular-nums; }
        .tile .label { color: var(--muted); font-size: 13px; }
        .tile.killed .value { color: var(--killed); } .tile.survived .value { color: var(--survived); }
        .tile.timeout .value { color: var(--timeout); } .tile.nocoverage .value { color: var(--nocoverage); }
        .score.good .value, .fscore.good { color: var(--killed); } .score.warning .value, .fscore.warning { color: var(--timeout); }
        .score.danger .value, .fscore.danger { color: var(--survived); }
        .filter { display: inline-block; margin-top: 12px; color: var(--muted); font-size: 14px; }
        details.file { background: var(--panel); border: 1px solid var(--line); border-radius: 8px; margin: 8px 0; overflow: hidden; }
        summary { cursor: pointer; padding: 10px 14px; display: flex; gap: 12px; align-items: baseline; flex-wrap: wrap; }
        summary .path { font-family: ui-monospace, "Cascadia Code", Consolas, monospace; font-weight: 600; }
        summary .fscore { font-variant-numeric: tabular-nums; } summary .counts { color: var(--muted); font-size: 13px; }
        table.code { width: 100%; border-collapse: collapse; font: 13px/1.55 ui-monospace, "Cascadia Code", Consolas, monospace; border-top: 1px solid var(--line); }
        td.n { width: 1%; padding: 0 10px; text-align: right; color: var(--muted); user-select: none; vertical-align: top; }
        td.src { white-space: pre; padding-right: 12px; }
        tr.line.killed td.src { background: var(--killed-bg); } tr.line.survived td.src { background: var(--survived-bg); }
        tr.line.timeout td.src { background: var(--timeout-bg); } tr.line.nocoverage td.src { background: var(--nocoverage-bg); }
        tr.line.other td.src { background: var(--other-bg); }
        td.b { width: 1%; padding: 0 6px 0 0; vertical-align: top; }
        td.src, code { font-variant-ligatures: none; }
        .badge { font: inherit; font-size: 11px; min-width: 20px; border: 0; border-radius: 10px; color: #fff; cursor: pointer; padding: 0 6px; }
        .badge.killed { background: var(--killed); } .badge.survived { background: var(--survived); } .badge.timeout { background: var(--timeout); }
        .badge.nocoverage { background: var(--nocoverage); } .badge.other { background: var(--other); }
        tr.mutants ul { list-style: none; margin: 4px 0 8px; padding: 0; font-family: system-ui, -apple-system, "Segoe UI", sans-serif; font-size: 13px; }
        tr.mutants li { padding: 2px 0; }
        .status { display: inline-block; min-width: 92px; font-weight: 600; }
        .status.killed { color: var(--killed); } .status.survived { color: var(--survived); } .status.timeout { color: var(--timeout); }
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
