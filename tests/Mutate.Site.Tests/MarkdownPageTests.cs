namespace MutateNet.Site.Tests;

public sealed class MarkdownPageTests
{
    [Theory]
    [InlineData("## Plain words", "plain-words")]
    [InlineData("## `.runsettings` files", "runsettings-files")]
    [InlineData("## FsCheck and CsCheck tests (C#)", "fscheck-and-cscheck-tests-c")]
    [InlineData("## 1.0.0-preview7, every feature", "100-preview7-every-feature")]
    [InlineData("## C\n\n## C", "c", "c-1")]
    public void Headings_have_the_anchors_of_GitHub(string text, params string[] anchors) => new MarkdownFile(text).Anchors.ShouldBe(anchors);

    [Fact]
    public void A_section_is_a_page_of_its_own_one_level_higher()
    {
        MarkdownPage page = new MarkdownFile("# File\n\n## One\n\na\n\n## Two `x`\n\nb\n\n### Deep\n\nc\n\n## Three\n\nd\n").Page("Two x")!;

        Assert.Multiple(
            () => page.Title.ShouldBe("Two x"),
            () => page.Sections.ShouldBe([new PageSection(1, "two-x", "Two x", "b"), new PageSection(2, "deep", "Deep", "c")]),
            () => page.Anchors.ShouldBe(["two-x", "deep"]),
            () => Html(page).ShouldBe("""
                <h1 id="two-x">Two <code>x</code></h1>
                <p>b</p>
                <h2 id="deep">Deep<a class="anchor" href="#deep" aria-label="Link to this section">#</a></h2>
                <p>c</p>

                """, StringCompareShould.IgnoreLineEndings));
    }

    [Fact]
    public void A_section_ends_at_a_heading_of_the_first_level_too() =>
        new MarkdownFile("## One\n\na\n\n# Two\n\nb\n").Page("One")!.Sections.ShouldBe([new PageSection(1, "one", "One", "a")]);

    [Fact]
    public void A_file_without_headings_has_no_title_and_no_sections()
    {
        MarkdownPage page = new MarkdownFile("Only text.").Page(null)!;

        Assert.Multiple(() => page.Title.ShouldBe(""), () => page.Sections.ShouldBeEmpty(), () => page.Description.ShouldBe("Only text."));
    }

    [Fact]
    public void The_text_of_a_section_has_no_markup()
    {
        const string text = "# Title\n\nSome **bold** `code`\nand [a link](x.md).\n\n- one\n- two\n\n| A | B |\n| --- | --- |\n| 1 | 2 |\n\n```\nnot this\n```\n";

        new MarkdownFile(text).Page(null)!.Sections.ShouldHaveSingleItem().Text.ShouldBe("Some bold code and a link. one two A B 1 2");
    }

    [Theory]
    [InlineData(160, "", 160)]
    [InlineData(100, " tail", 105)]
    public void Short_descriptions_stay_whole(int letters, string tail, int length)
    {
        string description = new MarkdownFile($"# T\n\n{new string('a', letters)}{tail}\n\nSecond.").Page(null)!.Description;

        Assert.Multiple(() => description.Length.ShouldBe(length), () => description.ShouldEndWith(tail));
    }

    [Theory]
    [InlineData("word,")]
    [InlineData("word;")]
    [InlineData("word:")]
    [InlineData("word.")]
    [InlineData("word")]
    public void Long_descriptions_end_after_a_word(string last)
    {
        string start = new('a', 100);

        new MarkdownFile($"{start} {last} {new string('b', 100)}").Page(null)!.Description.ShouldBe($"{start} word …");
    }

    [Fact]
    public void A_description_can_be_missing_or_reach_the_limit_exactly()
    {
        string first = new('a', 160);

        Assert.Multiple(
            () => new MarkdownFile("# T\n").Page(null)!.Description.ShouldBe(""),
            () => new MarkdownFile(first + "bbb").Page(null)!.Description.ShouldBe(first + " …"),
            () => new MarkdownFile($"{first} b").Page(null)!.Description.ShouldBe(first + " …"));
    }

    [Fact]
    public void Links_and_images_go_through_the_resolver_and_wide_blocks_scroll()
    {
        MarkdownPage page = new MarkdownFile("[a](b.md) ![c](d.png) https://example.org ~~old~~\n\n- [x] done\n\n| A | B |\n| --- | ---: |\n| 1 | 2 |\n\n```json\n{ \"a\": 1 }\n```\n\n    plain <x>\n").Page(null)!;

        page.ToHtml(link => "to:" + link).ShouldBe("""
            <p><a href="to:b.md">a</a> <img src="to:d.png" alt="c" /> <a href="to:https://example.org">https://example.org</a> <del>old</del></p>
            <ul class="contains-task-list">
            <li class="task-list-item"><input disabled="disabled" type="checkbox" checked="checked" /> done</li>
            </ul>
            <div class="scroll" tabindex="0">
            <table>
            <thead>
            <tr>
            <th>A</th>
            <th style="text-align: right;">B</th>
            </tr>
            </thead>
            <tbody>
            <tr>
            <td>1</td>
            <td style="text-align: right;">2</td>
            </tr>
            </tbody>
            </table>
            </div>
            <div class="code"><pre tabindex="0"><code>{ <span class="text">&quot;a&quot;</span>: 1 }</code></pre></div>
            <div class="code"><pre tabindex="0"><code>plain &lt;x&gt;</code></pre></div>

            """, StringCompareShould.IgnoreLineEndings);
    }

    private static string Html(MarkdownPage page) => page.ToHtml(link => link);
}
