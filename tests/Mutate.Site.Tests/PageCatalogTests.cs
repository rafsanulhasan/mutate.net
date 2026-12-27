namespace MutateNet.Site.Tests;

public sealed class PageCatalogTests : IDisposable
{
    private readonly TestRepository _repository = new();

    public void Dispose() => _repository.Dispose();

    [Fact]
    public void Pages_come_in_the_order_of_the_settings_and_new_files_at_the_end()
    {
        _repository.Write("docs/a-new-one.md", "# Something new\n");

        PageCatalog catalog = Catalog();

        Assert.Multiple(
            () => catalog.Problems.ShouldBeEmpty(),
            () => catalog.Pages.Select(p => $"{p.Group}: {p.Title} ({p.Source}, {p.Section ?? "all"}) at {p.Path}").ShouldBe([
                "Start: Quick start (README.md, Quick start) at docs/quick-start.html",
                "Start: Settings & more (docs/settings.md, all) at docs/settings.html",
                "Releases: Version 2.0 (docs/notes/2.0.md, all) at docs/notes/2.0.html",
                "Releases: Version 1.0 (docs/notes/1.0.md, all) at docs/notes/1.0.html",
                "More: Something new (docs/a-new-one.md, all) at docs/a-new-one.html",
                "More: Benchmarks (docs/benchmarks.md, all) at docs/benchmarks.html",
                "More: Next to other tools (docs/comparison.md, all) at docs/comparison.html"]));
    }

    [Theory]
    [InlineData("docs/deep/README.md", "docs/deep/index.html")]
    [InlineData("docs/deep/other.md", "docs/deep/other.html")]
    [InlineData("build/guide.md", "docs/build/guide.html")]
    [InlineData("build/README.md", "docs/build/index.html")]
    [InlineData("README.md", "docs/README.html")]
    public void An_address_follows_from_the_source(string source, string address)
    {
        _repository.Write(source, "# Title\n");

        Catalog(new PageEntry(source)).Pages[0].Path.ShouldBe(address);
    }

    [Theory]
    [InlineData("https://example.org/x.md#y", "https://example.org/x.md#y")]
    [InlineData("mailto:someone@example.org", "mailto:someone@example.org")]
    [InlineData("settings.md", "settings.html")]
    [InlineData("./settings.md#one-file", "settings.html#one-file")]
    [InlineData("notes/1.0.md", "notes/1.0.html")]
    [InlineData("#benchmarks", "#benchmarks")]
    [InlineData("benchmarks.md", "benchmarks.html")]
    [InlineData("../README.md#install", "quick-start.html#install")]
    [InlineData("../README.md#mutators", "https://github.com/owner/tool/blob/main/README.md#mutators")]
    [InlineData("../README.md", "https://github.com/owner/tool/blob/main/README.md")]
    [InlineData("secret.md#secret", "https://github.com/owner/tool/blob/main/docs/secret.md#secret")]
    [InlineData("../LICENSE", "https://github.com/owner/tool/blob/main/LICENSE")]
    [InlineData("../Functions.cs#L3", "https://github.com/owner/tool/blob/main/Functions.cs#L3")]
    [InlineData("../Functions.cs#a#b", "https://github.com/owner/tool/blob/main/Functions.cs#a#b")]
    [InlineData("../site/assets/", "https://github.com/owner/tool/tree/main/site/assets")]
    public void Links_lead_to_a_page_or_to_GitHub(string link, string expected)
    {
        PageCatalog catalog = Catalog();

        string address = catalog.Resolve(Page(catalog, "docs/benchmarks.md"), link);

        Assert.Multiple(() => address.ShouldBe(expected), () => catalog.Problems.ShouldBeEmpty());
    }

    [Theory]
    [InlineData("gone.md", "docs/benchmarks.md: gone.md leads to a file that is not there")]
    [InlineData("gone.md#x", "docs/benchmarks.md: gone.md#x leads to a file that is not there")]
    [InlineData("settings.md#gone", "docs/benchmarks.md: settings.md#gone leads to a heading that is not there")]
    [InlineData("../../LICENSE", "docs/benchmarks.md: ../../LICENSE leads to a file that is not there")]
    [InlineData("#gone", "docs/benchmarks.md: #gone leads to a heading that is not there")]
    public void Broken_links_are_problems(string link, string problem)
    {
        PageCatalog catalog = Catalog();

        string address = catalog.Resolve(Page(catalog, "docs/benchmarks.md"), link);

        Assert.Multiple(() => address.ShouldBe(link), () => catalog.Problems.ShouldBe([problem]));
    }

    [Fact]
    public void A_file_is_read_once()
    {
        PageCatalog catalog = Catalog();
        _repository.Delete("docs/settings.md");

        catalog.Resolve(Page(catalog, "docs/benchmarks.md"), "settings.md#gone");

        catalog.Problems.ShouldBe(["docs/benchmarks.md: settings.md#gone leads to a heading that is not there"]);
    }

    [Fact]
    public void A_whole_file_is_found_even_when_a_section_of_it_is_a_page_too()
    {
        PageCatalog catalog = Catalog(new PageEntry("README.md", "Quick start", "docs/start.html"), new PageEntry("README.md", Path: "docs/readme.html"));
        Page from = Page(catalog, "docs/benchmarks.md");

        Assert.Multiple(
            () => catalog.Resolve(from, "../README.md").ShouldBe("readme.html"),
            () => catalog.Resolve(from, "../README.md#install").ShouldBe("start.html#install"),
            () => catalog.Resolve(from, "../README.md#mutators").ShouldBe("readme.html#mutators"));
    }

    [Theory]
    [InlineData("a.html", "b.html", "b.html")]
    [InlineData("docs/a.html", "docs/b.html", "b.html")]
    [InlineData("docs/a.html", "docs/x/b.html", "x/b.html")]
    [InlineData("docs/x/a.html", "docs/y/b.html", "../y/b.html")]
    [InlineData("docs/x/a.html", "b.html", "../../b.html")]
    [InlineData("docs/a.html", "docs", "../docs")]
    [InlineData("docs/x/a.html", "other/x/b.html", "../../other/x/b.html")]
    [InlineData("docs/x/a.html", "", "../../")]
    [InlineData("a.html", "", "")]
    public void Addresses_are_relative(string from, string to, string expected) => PageCatalog.Relative(from, to).ShouldBe(expected);

    [Fact]
    public void Entries_that_cannot_be_pages_are_problems()
    {
        PageCatalog catalog = Catalog(
            new PageEntry("docs/gone.md"), new PageEntry("README.md", "Gone"), new PageEntry("README.md", "Install"), new PageEntry("docs/settings.md", Path: "docs/BENCHMARKS.html"), new PageEntry("docs/no-folder/*.md"));

        catalog.Problems.ShouldBe([
            "site.json: docs/gone.md is not there",
            "site.json: README.md has no section \"Gone\"",
            "site.json: README.md has no section \"Install\"",
            "site.json: docs/settings.md and docs/benchmarks.md are both at docs/BENCHMARKS.html"]);
    }

    [Fact]
    public void Settings_that_cannot_be_read_name_the_file()
    {
        string file = Path.Combine(_repository.Root, "site", "site.json");
        _repository.Write("site/site.json", "{ \"url\": 1 }");
        SiteException wrong = Should.Throw<SiteException>(() => SiteSettings.Load(file));
        _repository.Write("site/site.json", "{ \"url\": \"x\" }");
        SiteException missing = Should.Throw<SiteException>(() => SiteSettings.Load(file));
        _repository.Write("site/site.json", TestRepository.Settings.Replace("\"main\"", "null", StringComparison.Ordinal));
        SiteException nothing = Should.Throw<SiteException>(() => SiteSettings.Load(file));
        _repository.Write("site/site.json", "null");
        SiteException empty = Should.Throw<SiteException>(() => SiteSettings.Load(file));

        Assert.Multiple(
            () => wrong.Message.ShouldStartWith(file + ": "),
            () => missing.Message.ShouldContain("repository"),
            () => nothing.Message.ShouldContain("branch", Case.Insensitive),
            () => empty.Message.ShouldBe(file + ": empty"));
    }

    private PageCatalog Catalog(params PageEntry[] entries)
    {
        SiteSettings settings = SiteSettings.Load(Path.Combine(_repository.Root, "site", "site.json"));
        return new PageCatalog(_repository.Root, entries.Length == 0 ? settings : settings with { Groups = [new PageGroup("Group", entries)] });
    }

    private static Page Page(PageCatalog catalog, string source) => catalog.Pages.First(p => p.Source == source);
}
