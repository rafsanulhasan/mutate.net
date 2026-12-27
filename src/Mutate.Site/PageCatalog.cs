namespace MutateNet.Site;

/// <summary>The documentation's pages in the order of the menu, and where a link from one Markdown file to another leads.</summary>
public sealed class PageCatalog
{
    private const string UnlistedGroup = "More";

    private readonly string _root;
    private readonly SiteSettings _settings;
    private readonly Dictionary<string, MarkdownFile> _files = new(StringComparer.Ordinal);
    private readonly List<string> _problems = [];

    public PageCatalog(string root, SiteSettings settings)
    {
        _root = root;
        _settings = settings;
        List<Page> pages = [];
        foreach (PageGroup group in settings.Groups)
        {
            foreach (PageEntry entry in group.Pages.SelectMany(Expand))
            {
                Add(pages, group.Title, entry);
            }
        }

        // A new file in docs/ is on the site without anyone having to think of it.
        HashSet<string> known = [.. pages.Select(p => p.Source), .. settings.Exclude];
        foreach (string source in Markdown("docs").Where(s => !known.Contains(s)))
        {
            Add(pages, UnlistedGroup, new PageEntry(source));
        }

        _problems.AddRange(pages.GroupBy(p => p.Path, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1)
            .Select(g => $"site.json: {string.Join(" and ", g.Select(p => p.Source))} are both at {g.Key}"));
        Pages = pages;
    }

    public IReadOnlyList<Page> Pages { get; }

    /// <summary>Broken links and missing files, found so far.</summary>
    public IReadOnlyList<string> Problems => _problems;

    /// <summary>The address on the site (or on GitHub) for a link in <paramref name="from"/>.</summary>
    public string Resolve(Page from, string link)
    {
        if (link.Contains("://", StringComparison.Ordinal) || link.StartsWith("mailto:", StringComparison.Ordinal))
        {
            return link;
        }

        int hash = link.IndexOf('#', StringComparison.Ordinal);
        string path = hash < 0 ? link : link[..hash];
        string anchor = hash < 0 ? "" : link[(hash + 1)..];
        string target = path.Length == 0 ? from.Source : Combine(Folder(from.Source), path);
        string fragment = anchor.Length == 0 ? "" : "#" + anchor;

        if (anchor.Length > 0 && target.EndsWith(".md", StringComparison.Ordinal) && Load(target) is { } file && !file.Anchors.Contains(anchor))
        {
            _problems.Add($"{from.Source}: {link} leads to a heading that is not there");
            return link;
        }

        Page? page = Pages.FirstOrDefault(p => p.Source == target && (anchor.Length == 0 ? p.Section is null : p.Content.Anchors.Contains(anchor)));
        if (page is not null)
        {
            return page == from && anchor.Length > 0 ? fragment : Relative(from.Path, page.Path) + fragment;
        }

        string full = Path.Combine(_root, target);
        if (!File.Exists(full) && !Directory.Exists(full))
        {
            _problems.Add($"{from.Source}: {link} leads to a file that is not there");
            return link;
        }

        return $"{_settings.Repository}/{(Directory.Exists(full) ? "tree" : "blob")}/{_settings.Branch}/{target}{fragment}";
    }

    /// <summary>The way from one page to another, so that the site works at any address.</summary>
    public static string Relative(string from, string to)
    {
        string[] source = from.Split('/')[..^1];
        string[] target = to.Split('/');
        int same = 0;
        while (same < source.Length && same < target.Length - 1 && source[same] == target[same])
        {
            same++;
        }

        return string.Concat(Enumerable.Repeat("../", source.Length - same)) + string.Join('/', target[same..]);
    }

    private static string Folder(string file) => file.Contains('/', StringComparison.Ordinal) ? file[..file.LastIndexOf('/')] : "";

    private static string Combine(string folder, string path)
    {
        List<string> parts = [.. folder.Split('/', StringSplitOptions.RemoveEmptyEntries)];
        foreach (string part in path.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (part == ".." && parts.Count > 0)
            {
                parts.RemoveAt(parts.Count - 1);
            }
            else if (part != ".")
            {
                parts.Add(part);
            }
        }

        return string.Join('/', parts);
    }

    private static string DefaultPath(string source)
    {
        string path = source.EndsWith("/README.md", StringComparison.Ordinal) ? source[..^"README.md".Length] + "index.html" : source[..^".md".Length] + ".html";
        return path.StartsWith("docs/", StringComparison.Ordinal) ? path : "docs/" + path;
    }

    private void Add(List<Page> pages, string group, PageEntry entry)
    {
        if (Load(entry.Source) is not { } file)
        {
            _problems.Add($"site.json: {entry.Source} is not there");
        }
        else if (file.Page(entry.Section) is not { } content)
        {
            _problems.Add($"site.json: {entry.Source} has no section \"{entry.Section}\"");
        }
        else
        {
            pages.Add(new Page(group, entry.Source, entry.Section, entry.Path ?? DefaultPath(entry.Source), entry.Title ?? content.Title, content));
        }
    }

    private IEnumerable<PageEntry> Expand(PageEntry entry) => entry.Source.EndsWith("/*.md", StringComparison.Ordinal)
        ? Markdown(Folder(entry.Source)).Reverse().Select(source => entry with { Source = source })
        : [entry];

    private IEnumerable<string> Markdown(string folder)
    {
        string full = Path.Combine(_root, folder);
        return Directory.Exists(full) ? Directory.EnumerateFiles(full, "*.md").Select(f => $"{folder}/{Path.GetFileName(f)}").Order(StringComparer.Ordinal) : [];
    }

    private MarkdownFile? Load(string source)
    {
        if (!_files.TryGetValue(source, out MarkdownFile? file) && File.Exists(Path.Combine(_root, source)))
        {
            file = new MarkdownFile(File.ReadAllText(Path.Combine(_root, source)));
            _files.Add(source, file);
        }

        return file;
    }
}
