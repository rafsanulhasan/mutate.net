using MutateNet.Core;

namespace MutateNet.Dashboard.Tests;

public sealed class PagesTests
{
    private static readonly DateTimeOffset s_start = new(2026, 3, 4, 5, 6, 0, TimeSpan.Zero);
    private static readonly DashboardOptions s_options = new();

    // Every page is whole and has its content in <main>. The pages mix line endings: those of the system and those of
    // the source file.
    private static string Content(string html, string title)
    {
        html = Lines(html);
        Assert.StartsWith($"""
            <!DOCTYPE html>
            <html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
            <title>{title}</title><style>:root
            """.ReplaceLineEndings("\n"), html, StringComparison.Ordinal);
        string[] parts = html.Split("</style></head>\n<body><header class=\"top\"><a href=\"/\" class=\"brand\">mutate.net dashboard</a></header><main>\n");
        Assert.Equal(2, parts.Length);
        Assert.EndsWith("\n</main></body></html>", parts[1], StringComparison.Ordinal);
        return parts[1][..^"\n</main></body></html>".Length].TrimEnd('\n');
    }

    private static string Lines(string text) => text.ReplaceLineEndings("\n");

    private static ScorePoint Point(double hours, string module, double? score) =>
        new(s_start.AddHours(hours), module, score, score, Killed: 1, Survived: 2, Timeout: 3, HitLimit: 4, CompileError: 5, NoCoverage: 6, Total: 9, "1.0.0");

    [Fact]
    public void Home_tells_how_to_upload_the_first_report() =>
        Assert.Equal("""
            <h1>Projects</h1>
            <p class="empty">No reports yet. Run <code>dotnet mutate run --reporter dashboard --dashboard-url &lt;this site&gt;</code> with <code>MUTATE_DASHBOARD_API_KEY</code> set to upload one; see docs/dashboard.md.</p>
            """, Content(Pages.Home([], s_options), "mutate.net dashboard"), ignoreLineEndingDifferences: true);

    [Fact]
    public void Home_lists_the_projects_with_their_latest_score() =>
        Assert.Equal("""
            <h1>Projects</h1>
            <table class="grid"><thead><tr><th>Project</th><th>Latest version</th><th class="num">Score</th><th class="num">Versions</th><th class="num">Uploads</th><th>Last upload</th></tr></thead><tbody>
            <tr><td><a href="/projects/github.com%2Facme%2FR%26D">github.com/acme/R&amp;D</a></td><td><a href="/reports/github.com%2Facme%2FR%26D/a%2Fb?module=co%20re">a/b</a> <span class="muted">(co re)</span></td><td class="num score" style="color:#fe7d37">75.0%</td><td class="num">2</td><td class="num">7</td><td>2026-03-04 05:06 UTC</td></tr>
            <tr><td><a href="/projects/local">local</a></td><td><a href="/reports/local/main">main</a></td><td class="num score" style="color:#9f9f9f">unknown</td><td class="num">1</td><td class="num">1</td><td>2026-03-04 06:06 UTC</td></tr>
            </tbody></table>
            """,
            Content(Pages.Home([
                new ProjectSummary("github.com/acme/R&D", 2, 7, s_start, "a/b", "co re", 75),
                new ProjectSummary("local", 1, 1, s_start.AddHours(1), "main", "", null),
            ], s_options), "mutate.net dashboard"), ignoreLineEndingDifferences: true);

    [Fact]
    public void A_project_lists_its_versions_and_shows_the_history_and_the_badge_of_one()
    {
        IReadOnlyList<ScorePoint> history = [Point(0, "", 90)];
        string page = Pages.Project("github.com/acme/<app>",
            [new VersionSummary("main", "", 90, 10, 3, s_start), new VersionSummary("a/b", "core", 10, 20, 1, s_start.AddDays(1))],
            "main", history, s_options, "https://example.com/base");

        Assert.Equal($"""
            <nav class="crumbs"><a href="/">Projects</a> / github.com/acme/&lt;app&gt;</nav>
            <h1>github.com/acme/&lt;app&gt;</h1>
            <h2>Versions</h2><table class="grid"><thead><tr><th>Version</th><th>Module</th><th class="num">Score</th><th class="num">Mutants</th><th class="num">Uploads</th><th>Last upload</th><th></th></tr></thead><tbody>
            <tr class="selected"><td><a href="/reports/github.com%2Facme%2F%3Capp%3E/main">main</a></td><td><span class="muted">—</span></td><td class="num score" style="color:#4c1">90.0%</td><td class="num">10</td><td class="num">3</td><td>2026-03-04 05:06 UTC</td><td><a href="/projects/github.com%2Facme%2F%3Capp%3E?version=main">history</a></td></tr>
            <tr><td><a href="/reports/github.com%2Facme%2F%3Capp%3E/a%2Fb?module=core">a/b</a></td><td>core</td><td class="num score" style="color:#e05d44">10.0%</td><td class="num">20</td><td class="num">1</td><td>2026-03-05 05:06 UTC</td><td><a href="/projects/github.com%2Facme%2F%3Capp%3E?version=a%2Fb">history</a></td></tr>
            </tbody></table>
            <h2>Score history · main</h2>
            {Pages.Chart(history, s_options)}
            <h2>Badge</h2><p><img src="/api/badges/github.com%2Facme%2F%3Capp%3E/main" alt="mutation score"></p>
            <pre class="snippet">[![Mutation score](https://example.com/base/api/badges/github.com/acme/%3Capp%3E/main)](https://example.com/base/reports/github.com%2Facme%2F%3Capp%3E/main)</pre>
            """, Content(page, "github.com/acme/&lt;app&gt;"), ignoreLineEndingDifferences: true);
    }

    [Fact]
    public void Not_found_says_what_was_not_found() =>
        Assert.Equal("<nav class=\"crumbs\"><a href=\"/\">Projects</a></nav><h1>Not found</h1><p class=\"empty\">No &lt;b&gt;.</p>", Content(Pages.NotFound("No <b>."), "Not found"));

    [Fact]
    public void The_chart_of_one_score_has_it_in_the_middle() =>
        Assert.Equal("""
            <svg class="chart" viewBox="0 0 760 240" role="img" aria-label="Mutation score over time">
            <line class="grid" x1="40" x2="744" y1="212" y2="212"/><text class="axis" x="34" y="216" text-anchor="end">0</text>
            <line class="grid" x1="40" x2="744" y1="162" y2="162"/><text class="axis" x="34" y="166" text-anchor="end">25</text>
            <line class="grid" x1="40" x2="744" y1="112" y2="112"/><text class="axis" x="34" y="116" text-anchor="end">50</text>
            <line class="grid" x1="40" x2="744" y1="62" y2="62"/><text class="axis" x="34" y="66" text-anchor="end">75</text>
            <line class="grid" x1="40" x2="744" y1="12" y2="12"/><text class="axis" x="34" y="16" text-anchor="end">100</text>
            <line class="threshold high" x1="40" x2="744" y1="52" y2="52"><title>high threshold 80</title></line>
            <line class="threshold low" x1="40" x2="744" y1="92" y2="92"><title>low threshold 60</title></line>
            <text class="axis" x="40" y="232">2026-03-04 05:06 UTC</text>
            <polyline fill="none" stroke="#0969da" stroke-width="2" points="392,62"/>
            <circle cx="392" cy="62" r="3.5" fill="#0969da"><title>75.0% · 2026-03-04 05:06 UTC · 1 killed, 2 survived, 6 no coverage of 9 · not counted: 3 timeouts, 4 hit limits, 5 compile errors</title></circle>
            </svg>

            """, Pages.Chart([Point(0, "", 75)], s_options), ignoreLineEndingDifferences: true);

    [Fact]
    public void The_chart_has_a_line_and_a_legend_entry_for_each_module()
    {
        string svg = Lines(Pages.Chart([Point(0, "co<re", 50), Point(1, "", 100), Point(4, "co<re", 0), Point(9, "", null)], s_options));

        const string counts = "1 killed, 2 survived, 6 no coverage of 9 · not counted: 3 timeouts, 4 hit limits, 5 compile errors";
        Assert.EndsWith(Lines($"""
            <text class="axis" x="40" y="232">2026-03-04 05:06 UTC</text>
            <text class="axis" x="744" y="232" text-anchor="end">2026-03-04 09:06 UTC</text>
            <polyline fill="none" stroke="#0969da" stroke-width="2" points="40,112 744,212"/>
            <circle cx="40" cy="112" r="3.5" fill="#0969da"><title>50.0% · 2026-03-04 05:06 UTC · {counts} · co&lt;re</title></circle>
            <circle cx="744" cy="212" r="3.5" fill="#0969da"><title>0.0% · 2026-03-04 09:06 UTC · {counts} · co&lt;re</title></circle>
            <polyline fill="none" stroke="#8250df" stroke-width="2" points="216,12"/>
            <circle cx="216" cy="12" r="3.5" fill="#8250df"><title>100.0% · 2026-03-04 06:06 UTC · {counts}</title></circle>
            </svg>
            <p class="legend"><span class="key"><i style="background:#0969da"></i>co&lt;re</span><span class="key"><i style="background:#8250df"></i>(no module)</span></p>

            """), svg, StringComparison.Ordinal);
    }

    [Fact]
    public void Colours_start_over_after_the_sixth_module()
    {
        string svg = Pages.Chart([.. Enumerable.Range(1, 7).Select(i => Point(i, $"m{i}", 50))], s_options);

        Assert.Equal(["#0969da", "#8250df", "#bf3989", "#1a7f37", "#9a6700", "#cf222e", "#0969da"],
            svg.Split("<i style=\"background:").Skip(1).Select(p => p[..7]));
    }

    [Fact]
    public void Without_a_score_there_is_no_chart() =>
        Assert.Equal("<p class=\"empty\">No scores to chart yet.</p>", Pages.Chart([Point(0, "", null)], s_options));

    [Theory]
    [InlineData("github.com//app", "main", "/api/badges/github.com%2F%2Fapp/main")]
    [InlineData("github.com/acme/app", "a//b", "/api/badges/github.com%2Facme%2Fapp/a%2F%2Fb")]
    [InlineData("acme/team/app", "main", "/api/badges/acme%2Fteam%2Fapp/main")]
    public void Badge_links_that_would_not_parse_back_stay_encoded(string project, string version, string href) =>
        Assert.Equal(href, Pages.ReadableBadgeHref(project, version));

    [Fact]
    public void Links_name_the_module_only_when_there_is_one()
    {
        Assert.Equal("/reports/p/v?module=a%2Fb", Pages.ReportHref("p", "v", "a/b"));
        Assert.Equal("/reports/p/v", Pages.ReportHref("p", "v", ""));
        Assert.Equal("/api/badges/p/v?module=a%2Fb", Pages.BadgeHref("p", "v", "a/b"));
    }

    // The report itself is the tool's; the dashboard adds a line of its own above it.
    private static string Navigation(string? module, params string[] modules)
    {
        MutationReport report = TestDashboard.Report(1, 0);
        string json = System.Text.Encoding.UTF8.GetString(ReportUploadDocument.ToUtf8Bytes(report, null));
        string page = Pages.Report("a/b", "ma&in", module, new LatestReport(json, report.Score, s_start, "1.0.0", modules));

        string own = ReportFormats.Html(report, (_, _) => null);
        int body = own.IndexOf("<body>", StringComparison.Ordinal) + "<body>".Length;
        Assert.StartsWith(own[..body] + "<style>nav.mdash {", page, StringComparison.Ordinal);
        Assert.EndsWith("</nav>" + own[body..], page, StringComparison.Ordinal);
        string added = page[body..^(own.Length - body)];
        return added[(added.IndexOf("</style>", StringComparison.Ordinal) + "</style>".Length)..];
    }

    [Theory]
    [InlineData]
    [InlineData("")]
    public void A_report_has_navigation_on_top(params string[] modules) =>
        Assert.Equal("<nav class=\"mdash\"><a href=\"/\">Projects</a> / <a href=\"/projects/a%2Fb\">a/b</a> / <strong>ma&amp;in</strong>"
            + " · uploaded 2026-03-04 05:06 UTC · <a href=\"/api/reports/a%2Fb/ma%26in\">JSON</a></nav>", Navigation(null, modules));

    [Fact]
    public void A_report_links_to_the_reports_of_the_modules()
    {
        Assert.Equal("<nav class=\"mdash\"><a href=\"/\">Projects</a> / <a href=\"/projects/a%2Fb\">a/b</a> / <strong>ma&amp;in</strong> · modules:"
            + " <a href=\"/reports/a%2Fb/ma%26in\" class=\"on\">all</a> <a href=\"/reports/a%2Fb/ma%26in?module=core\">core</a>"
            + " · uploaded 2026-03-04 05:06 UTC · <a href=\"/api/reports/a%2Fb/ma%26in\">JSON</a></nav>", Navigation(null, "core"));
        Assert.Equal("<nav class=\"mdash\"><a href=\"/\">Projects</a> / <a href=\"/projects/a%2Fb\">a/b</a> / <strong>ma&amp;in</strong> · modules:"
            + " <a href=\"/reports/a%2Fb/ma%26in\">all</a> <a href=\"/reports/a%2Fb/ma%26in?module=core\">core</a> <a href=\"/reports/a%2Fb/ma%26in?module=web\" class=\"on\">web</a>"
            + " · uploaded 2026-03-04 05:06 UTC · <a href=\"/api/reports/a%2Fb/ma%26in?module=web\">JSON</a></nav>", Navigation("web", "", "core", "web"));
    }
}
