namespace MutateNet.Site.Tests;

public sealed class HighlighterTests
{
    [Theory]
    [InlineData("csharp")]
    [InlineData("razor")]
    [InlineData("ts")]
    [InlineData("js")]
    [InlineData("fsharp")]
    public void Code_has_words_texts_and_comments(string language) =>
        Highlighter.ToHtml("if (a < \"b\\\"\") return 'c'; // if \"x\"\n/* if\nx */ iffy", language).ShouldBe(
            "<span class=\"word\">if</span> (a &lt; <span class=\"text\">&quot;b\\&quot;&quot;</span>) <span class=\"word\">return</span> <span class=\"text\">&#39;c&#39;</span>; <span class=\"comment\">// if &quot;x&quot;</span>\n<span class=\"comment\">/* if\nx */</span> iffy");

    [Fact]
    public void Json_has_texts_words_and_comments() =>
        Highlighter.ToHtml("{ \"a\": true } // if", "json").ShouldBe("{ <span class=\"text\">&quot;a&quot;</span>: <span class=\"word\">true</span> } <span class=\"comment\">// if</span>");

    [Theory]
    [InlineData("powershell")]
    [InlineData("shell")]
    [InlineData("sh")]
    [InlineData("bash")]
    [InlineData("yaml")]
    [InlineData("python")]
    public void Commands_have_options_texts_and_comments(string language) =>
        Highlighter.ToHtml("run a-b C#x --max-mutants 2 -m '<y>' \"z\" # if", language).ShouldBe(
            "run a-b C#x <span class=\"word\">--max-mutants</span> 2 <span class=\"word\">-m</span> <span class=\"text\">&#39;&lt;y&gt;&#39;</span> <span class=\"text\">&quot;z&quot;</span> <span class=\"comment\"># if</span>");

    [Theory]
    [InlineData("text")]
    [InlineData("")]
    [InlineData(null)]
    public void Other_text_is_only_encoded(string? language) => Highlighter.ToHtml("if <a> \"b\" // c", language).ShouldBe("if &lt;a&gt; &quot;b&quot; // c");
}
