using System.Globalization;
using System.Net;
using System.Text;
using MutateNet.Core;

namespace MutateNet.Dashboard;

/// <summary>The dashboard's server-rendered pages: plain HTML with inline CSS, no script build.</summary>
internal static class Pages
{
    private static readonly CultureInfo s_invariant = CultureInfo.InvariantCulture;
    private static readonly string[] s_seriesColors = ["#0969da", "#8250df", "#bf3989", "#1a7f37", "#9a6700", "#cf222e"];

    /// <summary>Link to a project's page.</summary>
    public static string ProjectHref(string project) => "/projects/" + ReportPath.Encode(project);

    /// <summary>Link to a version's report page.</summary>
    public static string ReportHref(string project, string version, string? module = null) =>
        $"/reports/{ReportPath.Encode(project)}/{ReportPath.Encode(version)}{ModuleQuery(module)}";

    /// <summary>Link to a version's badge.</summary>
    public static string BadgeHref(string project, string version, string? module = null) =>
        $"/api/badges/{ReportPath.Encode(project)}/{ReportPath.Encode(version)}{ModuleQuery(module)}";

    /// <summary>
    /// A badge link for READMEs: host/owner/repo/version unencoded when the project has that shape (it then parses
    /// back the same way), else the encoded form.
    /// </summary>
    public static string ReadableBadgeHref(string project, string version)
    {
        string[] parts = project.Split('/');
        bool hostOwnerRepo = parts.Length == 3 && parts[0].Contains('.', StringComparison.Ordinal) && parts.All(p => p.Length > 0);
        bool plainVersion = version.Split('/').All(p => p.Length > 0);
        return hostOwnerRepo && plainVersion
            ? "/api/badges/" + string.Join('/', parts.Concat(version.Split('/')).Select(Uri.EscapeDataString))
            : BadgeHref(project, version);
    }

    /// <summary>The home page: every project.</summary>
    public static string Home(IReadOnlyList<ProjectSummary> projects, DashboardOptions options)
    {
        var body = new StringBuilder();
        body.AppendLine("<h1>Projects</h1>");
        if (projects.Count == 0)
        {
            body.AppendLine("<p class=\"empty\">No reports yet. Run <code>dotnet mutate run --reporter dashboard --dashboard-url &lt;this site&gt;</code> with <code>MUTATE_DASHBOARD_API_KEY</code> set to upload one; see docs/dashboard.md.</p>");
            return Layout("mutate.net dashboard", body.ToString());
        }

        body.AppendLine("<table class=\"grid\"><thead><tr><th>Project</th><th>Latest version</th><th class=\"num\">Score</th><th class=\"num\">Versions</th><th class=\"num\">Uploads</th><th>Last upload</th></tr></thead><tbody>");
        foreach (ProjectSummary p in projects)
        {
            string module = p.LatestModule.Length > 0 ? $" <span class=\"muted\">({E(p.LatestModule)})</span>" : "";
            body.AppendLine(s_invariant, $"<tr><td><a href=\"{E(ProjectHref(p.Project))}\">{E(p.Project)}</a></td><td><a href=\"{E(ReportHref(p.Project, p.LatestVersion, NullIfEmpty(p.LatestModule)))}\">{E(p.LatestVersion)}</a>{module}</td>{ScoreCell(p.LatestScore, options)}<td class=\"num\">{p.Versions}</td><td class=\"num\">{p.Uploads}</td><td>{Time(p.LastUpload)}</td></tr>");
        }

        body.AppendLine("</tbody></table>");
        return Layout("mutate.net dashboard", body.ToString());
    }

    /// <summary>A project's page: its versions and the score history of one of them.</summary>
    public static string Project(string project, IReadOnlyList<VersionSummary> versions, string? selected, IReadOnlyList<ScorePoint> history, DashboardOptions options, string origin)
    {
        var body = new StringBuilder();
        body.AppendLine(s_invariant, $"<nav class=\"crumbs\"><a href=\"/\">Projects</a> / {E(project)}</nav>");
        body.AppendLine(s_invariant, $"<h1>{E(project)}</h1>");
        if (versions.Count == 0)
        {
            body.AppendLine("<p class=\"empty\">No reports for this project.</p>");
            return Layout(project, body.ToString());
        }

        body.AppendLine("<h2>Versions</h2><table class=\"grid\"><thead><tr><th>Version</th><th>Module</th><th class=\"num\">Score</th><th class=\"num\">Mutants</th><th class=\"num\">Uploads</th><th>Last upload</th><th></th></tr></thead><tbody>");
        foreach (VersionSummary v in versions)
        {
            string module = NullIfEmpty(v.Module) is { } m ? E(m) : "<span class=\"muted\">—</span>";
            string historyHref = $"{ProjectHref(project)}?version={Uri.EscapeDataString(v.Version)}";
            body.AppendLine(s_invariant, $"<tr{(v.Version == selected ? " class=\"selected\"" : "")}><td><a href=\"{E(ReportHref(project, v.Version, NullIfEmpty(v.Module)))}\">{E(v.Version)}</a></td><td>{module}</td>{ScoreCell(v.Score, options)}<td class=\"num\">{v.Total}</td><td class=\"num\">{v.Uploads}</td><td>{Time(v.LastUpload)}</td><td><a href=\"{E(historyHref)}\">history</a></td></tr>");
        }

        body.AppendLine("</tbody></table>");

        if (selected is not null)
        {
            body.AppendLine(s_invariant, $"<h2>Score history · {E(selected)}</h2>");
            body.AppendLine(Chart(history, options));
            string badgeUrl = origin + ReadableBadgeHref(project, selected);
            string reportUrl = origin + ReportHref(project, selected);
            body.AppendLine(s_invariant, $"<h2>Badge</h2><p><img src=\"{E(BadgeHref(project, selected))}\" alt=\"mutation score\"></p>");
            body.AppendLine(s_invariant, $"<pre class=\"snippet\">[![Mutation score]({E(badgeUrl)})]({E(reportUrl)})</pre>");
        }

        return Layout(project, body.ToString());
    }

    /// <summary>
    /// A report page: the same HTML report the tool writes (mutate-report.html), with the dashboard's navigation on top.
    /// </summary>
    public static string Report(string project, string version, string? module, LatestReport latest)
    {
        (MutationReport report, Dictionary<string, Dictionary<string, string>> sources) = ReportUploadDocument.Read(Encoding.UTF8.GetBytes(latest.Json));
        string html = ReportFormats.Html(report, (p, file) =>
            sources.TryGetValue(p.Path, out Dictionary<string, string>? files) && files.TryGetValue(file, out string? text) ? text : null);

        var nav = new StringBuilder();
        nav.Append("<style>").Append(NavStyle).Append("</style><nav class=\"mdash\">");
        nav.Append(s_invariant, $"<a href=\"/\">Projects</a> / <a href=\"{E(ProjectHref(project))}\">{E(project)}</a> / <strong>{E(version)}</strong>");
        if (latest.Modules.Count > 1 || (latest.Modules.Count == 1 && latest.Modules[0].Length > 0))
        {
            nav.Append(" · modules:");
            nav.Append(s_invariant, $" <a href=\"{E(ReportHref(project, version))}\"{(module is null ? " class=\"on\"" : "")}>all</a>");
            foreach (string m in latest.Modules.Where(m => m.Length > 0))
            {
                nav.Append(s_invariant, $" <a href=\"{E(ReportHref(project, version, m))}\"{(m == module ? " class=\"on\"" : "")}>{E(m)}</a>");
            }
        }

        string jsonHref = $"/api/reports/{ReportPath.Encode(project)}/{ReportPath.Encode(version)}{ModuleQuery(module)}";
        nav.Append(s_invariant, $" · uploaded {Time(latest.UploadedAt)} · <a href=\"{E(jsonHref)}\">JSON</a></nav>");

        const string marker = "<body>";
        int at = html.IndexOf(marker, StringComparison.Ordinal);
        return at < 0 ? html : string.Concat(html.AsSpan(0, at + marker.Length), nav.ToString(), html.AsSpan(at + marker.Length));
    }

    /// <summary>A small error page.</summary>
    public static string NotFound(string message) =>
        Layout("Not found", $"<nav class=\"crumbs\"><a href=\"/\">Projects</a></nav><h1>Not found</h1><p class=\"empty\">{E(message)}</p>");

    /// <summary>An SVG line chart of the score over uploads; one line per module.</summary>
    internal static string Chart(IReadOnlyList<ScorePoint> history, DashboardOptions options)
    {
        var points = history.Where(p => p.Score is not null).ToList();
        if (points.Count == 0)
        {
            return "<p class=\"empty\">No scores to chart yet.</p>";
        }

        const int width = 760, height = 240, left = 40, right = 16, top = 12, bottom = 28;
        double plotWidth = width - left - right, plotHeight = height - top - bottom;
        long first = points.Min(p => p.UploadedAt.ToUnixTimeMilliseconds());
        long last = points.Max(p => p.UploadedAt.ToUnixTimeMilliseconds());
        double X(DateTimeOffset t) => last == first ? left + (plotWidth / 2) : left + (plotWidth * (t.ToUnixTimeMilliseconds() - first) / (last - first));
        double Y(double score) => top + (plotHeight * (100 - score) / 100);

        var svg = new StringBuilder();
        svg.AppendLine(s_invariant, $"<svg class=\"chart\" viewBox=\"0 0 {width} {height}\" role=\"img\" aria-label=\"Mutation score over time\">");
        foreach (int tick in (int[])[0, 25, 50, 75, 100])
        {
            svg.AppendLine(s_invariant, $"<line class=\"grid\" x1=\"{left}\" x2=\"{width - right}\" y1=\"{Y(tick):0.#}\" y2=\"{Y(tick):0.#}\"/><text class=\"axis\" x=\"{left - 6}\" y=\"{Y(tick) + 4:0.#}\" text-anchor=\"end\">{tick}</text>");
        }

        svg.AppendLine(s_invariant, $"<line class=\"threshold high\" x1=\"{left}\" x2=\"{width - right}\" y1=\"{Y(options.HighThreshold):0.#}\" y2=\"{Y(options.HighThreshold):0.#}\"><title>high threshold {options.HighThreshold}</title></line>");
        svg.AppendLine(s_invariant, $"<line class=\"threshold low\" x1=\"{left}\" x2=\"{width - right}\" y1=\"{Y(options.LowThreshold):0.#}\" y2=\"{Y(options.LowThreshold):0.#}\"><title>low threshold {options.LowThreshold}</title></line>");
        svg.AppendLine(s_invariant, $"<text class=\"axis\" x=\"{left}\" y=\"{height - 8}\">{Time(points[0].UploadedAt)}</text>");
        if (last != first)
        {
            svg.AppendLine(s_invariant, $"<text class=\"axis\" x=\"{width - right}\" y=\"{height - 8}\" text-anchor=\"end\">{Time(points[^1].UploadedAt)}</text>");
        }

        var series = points.GroupBy(p => p.Module, StringComparer.Ordinal).ToList();
        var legend = new StringBuilder();
        for (int i = 0; i < series.Count; i++)
        {
            string color = s_seriesColors[i % s_seriesColors.Length];
            var line = series[i].ToList();
            string coordinates = string.Join(' ', line.Select(p => string.Create(s_invariant, $"{X(p.UploadedAt):0.#},{Y(p.Score!.Value):0.#}")));
            svg.AppendLine(s_invariant, $"<polyline fill=\"none\" stroke=\"{color}\" stroke-width=\"2\" points=\"{coordinates}\"/>");
            foreach (ScorePoint p in line)
            {
                svg.AppendLine(s_invariant, $"<circle cx=\"{X(p.UploadedAt):0.#}\" cy=\"{Y(p.Score!.Value):0.#}\" r=\"3.5\" fill=\"{color}\"><title>{E(Badge.Text(p.Score))} · {Time(p.UploadedAt)} · {p.Killed} killed, {p.Survived} survived, {p.NoCoverage} no coverage of {p.Total} · not counted: {p.Timeout} timeouts, {p.HitLimit} hit limits, {p.CompileError} compile errors{(p.Module.Length > 0 ? " · " + E(p.Module) : "")}</title></circle>");
            }

            if (series.Count > 1)
            {
                legend.Append(s_invariant, $"<span class=\"key\"><i style=\"background:{color}\"></i>{E(series[i].Key.Length > 0 ? series[i].Key : "(no module)")}</span>");
            }
        }

        svg.AppendLine("</svg>");
        if (legend.Length > 0)
        {
            svg.Append("<p class=\"legend\">").Append(legend).AppendLine("</p>");
        }

        return svg.ToString();
    }

    private static string Layout(string title, string body) => $"""
        <!DOCTYPE html>
        <html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
        <title>{E(title)}</title><style>{Style}</style></head>
        <body><header class="top"><a href="/" class="brand">mutate.net dashboard</a></header><main>
        {body}
        </main></body></html>
        """;

    private static string ScoreCell(double? score, DashboardOptions options) =>
        $"<td class=\"num score\" style=\"color:{Badge.Color(score, options.HighThreshold, options.LowThreshold)}\">{E(Badge.Text(score))}</td>";

    private static string Time(DateTimeOffset time) => time.UtcDateTime.ToString("yyyy-MM-dd HH:mm", s_invariant) + " UTC";

    private static string ModuleQuery(string? module) => module is { Length: > 0 } ? "?module=" + Uri.EscapeDataString(module) : "";

    private static string? NullIfEmpty(string value) => value.Length == 0 ? null : value;

    private static string E(string text) => WebUtility.HtmlEncode(text);

    private const string NavStyle = """
        nav.mdash { max-width: 1100px; margin: 0 auto; padding: 12px 24px 0; font: 14px/1.5 system-ui, -apple-system, "Segoe UI", sans-serif; color: #656d76; }
        nav.mdash a { color: inherit; } nav.mdash a.on { font-weight: 600; color: inherit; } nav.mdash strong { color: CanvasText; }
        """;

    private const string Style = """
        :root { color-scheme: light dark; --bg: #fbfbfa; --fg: #1f2328; --muted: #656d76; --line: #e4e4e0; --panel: #ffffff; --link: #0969da; }
        @media (prefers-color-scheme: dark) { :root { --bg: #0d1117; --fg: #e6edf3; --muted: #8d96a0; --line: #30363d; --panel: #161b22; --link: #4493f8; } }
        * { box-sizing: border-box; }
        body { margin: 0; background: var(--bg); color: var(--fg); font: 15px/1.5 system-ui, -apple-system, "Segoe UI", sans-serif; }
        a { color: var(--link); text-decoration: none; } a:hover { text-decoration: underline; }
        header.top { border-bottom: 1px solid var(--line); background: var(--panel); padding: 12px 24px; }
        .brand { font-weight: 700; color: var(--fg); }
        main { max-width: 1100px; margin: 0 auto; padding: 24px; }
        h1 { font-size: 24px; margin: 0 0 16px; } h2 { font-size: 18px; margin: 28px 0 10px; }
        .crumbs { color: var(--muted); font-size: 14px; margin-bottom: 8px; }
        .muted, .empty { color: var(--muted); }
        table.grid { width: 100%; border-collapse: collapse; background: var(--panel); border: 1px solid var(--line); border-radius: 8px; overflow: hidden; }
        table.grid th, table.grid td { padding: 8px 12px; border-bottom: 1px solid var(--line); text-align: left; }
        table.grid th { font-size: 13px; color: var(--muted); font-weight: 600; }
        table.grid tr:last-child td { border-bottom: 0; } tr.selected td { background: color-mix(in srgb, var(--link) 8%, transparent); }
        .num { text-align: right !important; font-variant-numeric: tabular-nums; } .score { font-weight: 600; }
        svg.chart { width: 100%; height: auto; background: var(--panel); border: 1px solid var(--line); border-radius: 8px; }
        svg.chart .grid { stroke: var(--line); } svg.chart .axis { fill: var(--muted); font-size: 11px; }
        svg.chart .threshold { stroke-dasharray: 4 4; stroke-width: 1; } svg.chart .high { stroke: #4c1; } svg.chart .low { stroke: #e05d44; }
        .legend { color: var(--muted); font-size: 13px; } .key { margin-right: 14px; } .key i { display: inline-block; width: 10px; height: 10px; border-radius: 2px; margin-right: 6px; }
        pre.snippet, code { font-family: ui-monospace, "Cascadia Code", Consolas, monospace; font-size: 13px; }
        pre.snippet { background: var(--panel); border: 1px solid var(--line); border-radius: 8px; padding: 10px 12px; overflow-x: auto; }
        """;
}
