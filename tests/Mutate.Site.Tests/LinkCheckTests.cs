namespace MutateNet.Site.Tests;

public sealed class LinkCheckTests
{
    [Theory]
    [InlineData("other.html")]
    [InlineData("other.html#there")]
    [InlineData("other.html#a%20b")]
    [InlineData("#here")]
    [InlineData("#")]
    [InlineData("../index.html")]
    [InlineData("../")]
    [InlineData("sub/")]
    [InlineData("../assets/site.css")]
    [InlineData("https://example.org/gone")]
    [InlineData("mailto:x")]
    public void Good_links_are_no_problem(string link) => Check(link).ShouldBeEmpty();

    [Theory]
    [InlineData("gone.html", "docs/page.html: gone.html leads nowhere")]
    [InlineData("gone.html#x", "docs/page.html: gone.html#x leads nowhere")]
    [InlineData("other.html#gone", "docs/page.html: other.html#gone leads to an anchor that is not there")]
    [InlineData("#gone", "docs/page.html: #gone leads to an anchor that is not there")]
    [InlineData("assets/site.css", "docs/page.html: assets/site.css leads nowhere")]
    public void Broken_links_are_told_once(string link, string problem) => Check(link).ShouldBe([problem]);

    private static IReadOnlyList<string> Check(string link) => LinkCheck.Run(
        new Dictionary<string, string>
        {
            ["docs/page.html"] = $"<p id=\"here\"><a href=\"{link}\">a</a><a class=\"x\" href=\"{link}\">b</a><img src=\"{link}\"><i id=\"\"></i></p>",
            ["docs/other.html"] = "<p class=\"x\" id=\"there\"></p><p id=\"a b\"></p>",
            ["docs/sub/index.html"] = "",
            ["index.html"] = "",
        },
        file => file == "assets/site.css");
}
