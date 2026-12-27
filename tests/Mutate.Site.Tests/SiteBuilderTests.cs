using System.Text.Json;
using System.Xml.Linq;

namespace MutateNet.Site.Tests;

public sealed class SiteBuilderTests : IDisposable
{
    private readonly TestRepository _repository = new();

    public void Dispose() => _repository.Dispose();

    [Fact]
    public void Builds_every_page_and_copies_the_assets()
    {
        int pages = Should.NotThrow(() => new SiteBuilder(_repository.Root).Build(_repository.Output));

        string[] files = [.. Directory.EnumerateFiles(_repository.Output, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(_repository.Output, f).Replace('\\', '/')).Order(StringComparer.Ordinal)];
        Assert.Multiple(
            () => pages.ShouldBe(9),
            () => files.ShouldBe([
                ".nojekyll", "404.html", "assets/a/icon.svg", "docs/benchmarks.html", "docs/comparison.html", "docs/notes/1.0.html", "docs/notes/2.0.html",
                "docs/quick-start.html", "docs/settings.html", "features.html", "index.html", "robots.txt", "search.json", "sitemap.xml"]),
            () => _repository.Built("assets/a/icon.svg").ShouldBe("<svg/>"),
            () => _repository.Built(".nojekyll").ShouldBe(""));
    }

    [Fact]
    public void Each_page_gets_its_own_head()
    {
        Build();

        Assert.Multiple(
            () => Head("index.html").ShouldBe("<title>mutate.net: mutation testing for .NET and more</title>|Fast &amp; small.|home||https://example.org/tool/|https://example.org/tool/|https://github.com/owner/tool"),
            () => Head("features.html").ShouldBe("<title>Features · mutate.net</title>|What mutate.net does: languages, test runners, speed, reports, the dashboard and more.|features||https://example.org/tool/features.html|https://example.org/tool/|https://github.com/owner/tool"),
            () => Head("404.html").ShouldBe("<title>Page not found · mutate.net</title>|This page is not there.|missing|https://example.org/tool/|https://example.org/tool/404.html|https://example.org/tool/|https://github.com/owner/tool"),
            () => Head("docs/settings.html").ShouldBe("<title>Settings &amp; more · mutate.net</title>|How to set things.|docs|../|https://example.org/tool/docs/settings.html|https://example.org/tool/|https://github.com/owner/tool"),
            () => Head("docs/notes/1.0.html").ShouldContain("|docs|../../|"));
    }

    [Fact]
    public void Templates_get_the_facts()
    {
        Build();

        Assert.Multiple(
            () => _repository.Built("index.html").ShouldContain("<p>1.2.3 Fast &amp; small. https://github.com/owner/tool</p>"),
            () => _repository.Built("features.html").ShouldEndWith("<p>features of 1.2.3</p>"),
            () => _repository.Built("404.html").ShouldEndWith("<p>missing, go to https://example.org/tool/</p>"));
    }

    [Fact]
    public void A_page_of_the_docs_has_the_menu_the_text_its_neighbours_and_its_headings()
    {
        Build();

        Body("docs/settings.html").ShouldBe("""
            <div class="docs">
            <nav class="menu" id="menu" aria-label="Documentation">
            <details open><summary>Start</summary><ul>
            <li><a href="quick-start.html">Quick start</a></li>
            <li><a href="settings.html" aria-current="page">Settings &amp; more</a></li>
            </ul></details>
            <details><summary>Releases</summary><ul>
            <li><a href="notes/2.0.html">Version 2.0</a></li>
            <li><a href="notes/1.0.html">Version 1.0</a></li>
            </ul></details>
            <details><summary>More</summary><ul>
            <li><a href="benchmarks.html">Benchmarks</a></li>
            <li><a href="comparison.html">Next to other tools</a></li>
            </ul></details>
            </nav>
            <main id="main">
            <article>
            <h1 id="settings-files">Settings files</h1>
            <p>How to set <code>things</code>.</p>
            <h2 id="one-file">One file<a class="anchor" href="#one-file" aria-label="Link to this section">#</a></h2>
            <p>See <a href="quick-start.html#install">the start</a> &amp; more.</p>
            </article>
            <footer class="page-end">
            <a class="edit" href="https://github.com/owner/tool/edit/main/docs/settings.md">Edit this page on GitHub</a>
            <div class="turn"><a rel="prev" href="quick-start.html"><span>Previous</span>Quick start</a><a rel="next" href="notes/2.0.html"><span>Next</span>Version 2.0</a></div>
            </footer>
            </main>
            <nav class="toc" aria-label="On this page">
            </nav>
            </div>

            """, StringCompareShould.IgnoreLineEndings);
    }

    [Fact]
    public void The_first_and_the_last_page_have_one_neighbour()
    {
        Build();

        Assert.Multiple(
            () => _repository.Built("docs/quick-start.html").ShouldContain("<div class=\"turn\"><a rel=\"next\" href=\"settings.html\"><span>Next</span>Settings &amp; more</a></div>"),
            () => _repository.Built("docs/comparison.html").ShouldContain("<div class=\"turn\"><a rel=\"prev\" href=\"benchmarks.html\"><span>Previous</span>Benchmarks</a></div>"));
    }

    [Fact]
    public void Pages_with_two_headings_or_more_list_them_down_to_the_third_level()
    {
        _repository.Write("docs/settings.md", "# Settings\n\n## One file\n\n### A & B\n\n#### Too deep\n");
        Build();

        _repository.Built("docs/settings.html").Replace("\r\n", "\n", StringComparison.Ordinal).ShouldContain("""
            <nav class="toc" aria-label="On this page">
            <b>On this page</b>
            <ul>
            <li class="level-2"><a href="#one-file">One file</a></li>
            <li class="level-3"><a href="#a--b">A &amp; B</a></li>
            </ul>
            </nav>
            """.Replace("\r\n", "\n", StringComparison.Ordinal));
    }

    [Fact]
    public void The_search_index_has_an_entry_for_each_heading_with_the_start_of_its_text()
    {
        _repository.Write("docs/notes/1.0.md", $"# Version 1.0\n\n{new string('a', 600)}\n\n## More\n\n{new string('b', 601)}\n");
        Build();

        using JsonDocument index = JsonDocument.Parse(_repository.Built("search.json"));
        string[] entries = [.. index.RootElement.EnumerateArray().Select(e => string.Join('|', e.EnumerateObject().Select(p => $"{p.Name}={p.Value.GetString()}")))];
        Assert.Multiple(
            () => entries.Length.ShouldBe(9),
            () => entries[0].ShouldBe("page=Quick start|heading=Quick start|url=docs/quick-start.html#quick-start|text=Start here, then see the mutators, settings and the license."),
            () => entries[2].ShouldBe("page=Settings & more|heading=Settings files|url=docs/settings.html#settings-files|text=How to set things."),
            () => entries.ShouldContain($"page=Version 1.0|heading=Version 1.0|url=docs/notes/1.0.html#version-10|text={new string('a', 600)}"),
            () => entries.ShouldContain($"page=Version 1.0|heading=More|url=docs/notes/1.0.html#more|text={new string('b', 600)}"),
            () => _repository.Built("search.json").ShouldContain("Settings & more", Case.Sensitive));
    }

    [Fact]
    public void Search_engines_get_every_page_but_the_missing_one()
    {
        Build();

        XNamespace map = "http://www.sitemaps.org/schemas/sitemap/0.9";
        Assert.Multiple(
            () => XDocument.Parse(_repository.Built("sitemap.xml")).Root!.Elements(map + "url").Select(u => u.Element(map + "loc")!.Value).ShouldBe([
                "https://example.org/tool/docs/benchmarks.html", "https://example.org/tool/docs/comparison.html", "https://example.org/tool/docs/notes/1.0.html",
                "https://example.org/tool/docs/notes/2.0.html", "https://example.org/tool/docs/quick-start.html", "https://example.org/tool/docs/settings.html",
                "https://example.org/tool/features.html", "https://example.org/tool/"]),
            () => _repository.Built("robots.txt").ShouldBe("User-agent: *\nAllow: /\nSitemap: https://example.org/tool/sitemap.xml\n"));
    }

    [Fact]
    public void A_new_build_replaces_the_old_one()
    {
        Build();
        File.WriteAllText(Path.Combine(_repository.Output, "docs", "old.html"), "old");
        Build();

        File.Exists(Path.Combine(_repository.Output, "docs", "old.html")).ShouldBeFalse();
    }

    [Fact]
    public void Problems_in_the_docs_and_in_the_templates_are_all_told_once()
    {
        _repository.Replace("docs/settings.md", "## One file", "## Two files\n\n[a](gone.md) [a](gone.md)");
        _repository.Write("site/features.html", "<a href=\"docs/nowhere.html\">x</a>");

        _repository.Problems().ShouldBe([
            "README.md: docs/settings.md#one-file leads to a heading that is not there",
            "docs/settings.md: gone.md leads to a file that is not there",
            "docs/quick-start.html: docs/settings.md#one-file leads nowhere",
            "docs/settings.html: gone.md leads nowhere",
            "index.html: docs/settings.html#one-file leads to an anchor that is not there",
            "features.html: docs/nowhere.html leads nowhere"]);
    }

    private void Build() => new SiteBuilder(_repository.Root).Build(_repository.Output);

    private string Head(string page) => _repository.Built(page).Split('\n')[0].TrimEnd('\r');

    private string Body(string page) => _repository.Built(page).Split('\n', 2)[1];
}
