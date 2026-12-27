using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace MutateNet.Site;

/// <summary>Builds the website: the landing page, the features page, a page for each Markdown file, the search index and the sitemap.</summary>
public sealed class SiteBuilder
{
    private const string NotFoundPage = "404.html";

    private static readonly JsonSerializerOptions IndexOptions = new(JsonSerializerDefaults.Web) { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private readonly string _root;
    private readonly string _templates;
    private readonly SiteSettings _settings;
    private readonly PageCatalog _catalog;

    public SiteBuilder(string root)
    {
        _root = root;
        _templates = Path.Combine(root, "site");
        _settings = SiteSettings.Load(Path.Combine(_templates, "site.json"));
        _catalog = new PageCatalog(root, _settings);
    }

    /// <summary>Writes the site to <paramref name="output"/> and returns the number of pages. Nothing is written when there is a problem.</summary>
    public int Build(string output)
    {
        Dictionary<string, string> facts = Facts.Read(_root);
        facts["demo"] = Demo.ToHtml(_root);
        facts["repository"] = _settings.Repository;
        facts["site"] = _settings.Url;

        Dictionary<string, string> pages = [];
        void Add(string path, string title, string description, string area, string body) => pages[path] = Layout(path, title, description, area, body);
        foreach (Page page in _catalog.Pages)
        {
            Add(page.Path, page.Title, page.Content.Description, "docs", DocsBody(page));
        }

        Add("index.html", "", facts["tagline"], "home", Fill("home.html", facts));
        Add("features.html", "Features", "What mutate.net does: languages, test runners, speed, reports, the dashboard and more.", "features", Fill("features.html", facts));
        Add(NotFoundPage, "Page not found", "This page is not there.", "missing", Fill(NotFoundPage, facts));

        string[] problems = [.. _catalog.Problems, .. LinkCheck.Run(pages, file => File.Exists(Path.Combine(_templates, file)))];
        if (problems.Length > 0)
        {
            throw new SiteException([.. problems.Distinct()]);
        }

        Write(output, pages);
        return pages.Count;
    }

    private string Fill(string file, IReadOnlyDictionary<string, string> values) => Template.Fill(Path.Combine(_templates, file), values);

    private void Write(string output, Dictionary<string, string> pages)
    {
        if (Directory.Exists(output))
        {
            Directory.Delete(output, recursive: true);
        }

        Copy(Path.Combine(_templates, "assets"), Path.Combine(output, "assets"));
        foreach ((string path, string html) in pages)
        {
            WriteText(output, path, html);
        }

        WriteText(output, "search.json", SearchIndex());
        WriteText(output, "sitemap.xml", Sitemap(pages.Keys.Where(p => p != NotFoundPage)));
        WriteText(output, "robots.txt", $"User-agent: *\nAllow: /\nSitemap: {_settings.Url}sitemap.xml\n");

        // Without this file GitHub runs Jekyll over the pages.
        WriteText(output, ".nojekyll", "");
    }

    private static void Copy(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (string file in Directory.EnumerateFiles(from))
        {
            File.Copy(file, Path.Combine(to, Path.GetFileName(file)));
        }

        foreach (string folder in Directory.EnumerateDirectories(from))
        {
            Copy(folder, Path.Combine(to, Path.GetFileName(folder)));
        }
    }

    private static void WriteText(string output, string path, string text)
    {
        string file = Path.Combine(output, path);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, text);
    }

    private string Layout(string path, string title, string description, string area, string body) => Fill("layout.html", new Dictionary<string, string>
    {
        ["title"] = title.Length == 0 ? "mutate.net: mutation testing for .NET and more" : $"{WebUtility.HtmlEncode(title)} · mutate.net",
        ["description"] = WebUtility.HtmlEncode(WebUtility.HtmlDecode(description)),
        ["area"] = area,

        // GitHub shows 404.html at whatever address was asked for, so only full addresses work there.
        ["root"] = path == NotFoundPage ? _settings.Url : PageCatalog.Relative(path, ""),
        ["address"] = _settings.Url + (path == "index.html" ? "" : path),
        ["site"] = _settings.Url,
        ["repository"] = _settings.Repository,
        ["body"] = body,
    });

    private string DocsBody(Page page)
    {
        int index = _catalog.Pages.ToList().IndexOf(page);
        StringBuilder html = new();
        html.Append("<div class=\"docs\">\n<nav class=\"menu\" id=\"menu\" aria-label=\"Documentation\">\n");
        foreach (IGrouping<string, Page> group in _catalog.Pages.GroupBy(p => p.Group))
        {
            html.Append(CultureInfo.InvariantCulture, $"<details{(group.Key == page.Group ? " open" : "")}><summary>{WebUtility.HtmlEncode(group.Key)}</summary><ul>\n");
            foreach (Page item in group)
            {
                html.Append(CultureInfo.InvariantCulture, $"<li><a href=\"{PageCatalog.Relative(page.Path, item.Path)}\"{(item == page ? " aria-current=\"page\"" : "")}>{WebUtility.HtmlEncode(item.Title)}</a></li>\n");
            }

            html.Append("</ul></details>\n");
        }

        html.Append("</nav>\n<main id=\"main\">\n<article>\n").Append(page.Content.ToHtml(link => _catalog.Resolve(page, link))).Append("</article>\n<footer class=\"page-end\">\n");
        html.Append(CultureInfo.InvariantCulture, $"<a class=\"edit\" href=\"{_settings.Repository}/edit/{_settings.Branch}/{page.Source}\">Edit this page on GitHub</a>\n<div class=\"turn\">");
        AddTurn(html, page, index - 1, "prev", "Previous");
        AddTurn(html, page, index + 1, "next", "Next");
        html.Append("</div>\n</footer>\n</main>\n");

        PageSection[] sections = [.. page.Content.Sections.Where(s => s.Level is 2 or 3)];
        html.Append("<nav class=\"toc\" aria-label=\"On this page\">\n");
        if (sections.Length > 1)
        {
            html.Append("<b>On this page</b>\n<ul>\n");
            foreach (PageSection section in sections)
            {
                html.Append(CultureInfo.InvariantCulture, $"<li class=\"level-{section.Level}\"><a href=\"#{section.Id}\">{WebUtility.HtmlEncode(section.Title)}</a></li>\n");
            }

            html.Append("</ul>\n");
        }

        return html.Append("</nav>\n</div>\n").ToString();
    }

    private void AddTurn(StringBuilder html, Page from, int index, string relation, string label)
    {
        if (index >= 0 && index < _catalog.Pages.Count)
        {
            Page to = _catalog.Pages[index];
            html.Append(CultureInfo.InvariantCulture, $"<a rel=\"{relation}\" href=\"{PageCatalog.Relative(from.Path, to.Path)}\"><span>{label}</span>{WebUtility.HtmlEncode(to.Title)}</a>");
        }
    }

    /// <summary>One entry for each heading, for assets/search.js: the page, the heading, its address and the start of its text.</summary>
    private string SearchIndex() => JsonSerializer.Serialize(
        _catalog.Pages.SelectMany(page => page.Content.Sections.Select(section => new
        {
            Page = page.Title,
            Heading = section.Title,
            Url = $"{page.Path}#{section.Id}",
            Text = section.Text[..Math.Min(600, section.Text.Length)],
        })),
        IndexOptions);

    private string Sitemap(IEnumerable<string> paths) =>
        "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<urlset xmlns=\"http://www.sitemaps.org/schemas/sitemap/0.9\">\n"
        + string.Concat(paths.Order(StringComparer.Ordinal).Select(p => $"<url><loc>{_settings.Url}{(p == "index.html" ? "" : p)}</loc></url>\n"))
        + "</urlset>\n";
}
