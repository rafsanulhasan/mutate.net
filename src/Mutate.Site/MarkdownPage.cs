using System.Text;
using System.Text.RegularExpressions;
using Markdig;
using Markdig.Extensions.Tables;
using Markdig.Renderers;
using Markdig.Renderers.Html;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace MutateNet.Site;

/// <summary>A heading of a page, and the plain text up to the next one.</summary>
public sealed record PageSection(int Level, string Id, string Title, string Text);

/// <summary>The blocks of a Markdown file that make up a page.</summary>
public sealed partial class MarkdownPage
{
    private readonly IReadOnlyList<Block> _blocks;
    private readonly int _raise;

    internal MarkdownPage(IReadOnlyList<Block> blocks, int raise)
    {
        _blocks = blocks;
        _raise = raise;
        Sections = ReadSections();
        Anchors = Sections.Select(s => s.Id).ToHashSet(StringComparer.Ordinal);
    }

    public IReadOnlyList<PageSection> Sections { get; }

    public IReadOnlySet<string> Anchors { get; }

    public string Title => Sections.Count > 0 ? Sections[0].Title : "";

    /// <summary>The first paragraph, cut after a word, for search engines and link previews.</summary>
    public string Description
    {
        get
        {
            string text = _blocks.OfType<ParagraphBlock>().Select(Text).FirstOrDefault() ?? "";
            const int longest = 160;
            return text.Length <= longest ? text : Beginning().Match(text).Value.TrimEnd(',', ';', ':', '.') + " …";
        }
    }

    /// <summary>The page as HTML, with every link passed through <paramref name="resolve"/>.</summary>
    public string ToHtml(Func<string, string> resolve)
    {
        using StringWriter writer = new();
        HtmlRenderer renderer = new(writer) { LinkRewriter = resolve };
        MarkdownFile.Pipeline.Setup(renderer);
        renderer.ObjectRenderers.Replace<CodeBlockRenderer>(new HighlightedCodeRenderer());
        renderer.ObjectRenderers.Replace<HeadingRenderer>(new LinkedHeadingRenderer(_raise));
        renderer.ObjectRenderers.Replace<HtmlTableRenderer>(new ScrollingTableRenderer());
        foreach (Block block in _blocks)
        {
            renderer.Render(block);
        }

        return writer.ToString();
    }

    /// <summary>What a reader sees of a block, without its markup.</summary>
    internal static string Text(MarkdownObject block)
    {
        StringBuilder text = new();

        // A block without child blocks does not count its text as descendants.
        foreach (MarkdownObject item in block is LeafBlock { Inline: { } inline } ? inline.Descendants() : block.Descendants())
        {
            text.Append(item switch
            {
                LiteralInline literal => literal.Content.ToString(),
                CodeInline code => code.Content,
                LineBreakInline or TableCell or ParagraphBlock => " ",
                _ => "",
            });
        }

        return Spaces().Replace(text.ToString(), " ").Trim();
    }

    private List<PageSection> ReadSections()
    {
        List<PageSection> sections = [];
        foreach (Block block in _blocks)
        {
            if (block is HeadingBlock heading)
            {
                sections.Add(new PageSection(heading.Level - _raise, heading.GetAttributes().Id!, Text(heading), ""));
            }
            else if (sections.Count > 0)
            {
                PageSection last = sections[^1];
                sections[^1] = last with { Text = $"{last.Text} {Text(block)}".Trim() };
            }
        }

        return sections;
    }

    /// <summary>As many whole words as fit in 160 characters, or the start of a word that is longer.</summary>
    [GeneratedRegex("^.{1,160}(?= )|^.{160}")]
    private static partial Regex Beginning();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    /// <summary>A heading that links to itself.</summary>
    private sealed class LinkedHeadingRenderer(int raise) : HtmlObjectRenderer<HeadingBlock>
    {
        protected override void Write(HtmlRenderer renderer, HeadingBlock obj)
        {
            string id = obj.GetAttributes().Id!;
            int level = obj.Level - raise;
            renderer.Write($"<h{level} id=\"{id}\">").WriteLeafInline(obj);
            renderer.WriteLine(level == 1 ? "</h1>" : $"<a class=\"anchor\" href=\"#{id}\" aria-label=\"Link to this section\">#</a></h{level}>");
        }
    }

    private sealed class HighlightedCodeRenderer : HtmlObjectRenderer<CodeBlock>
    {
        protected override void Write(HtmlRenderer renderer, CodeBlock obj)
        {
            renderer.Write("<div class=\"code\"><pre tabindex=\"0\"><code>").Write(Highlighter.ToHtml(obj.Lines.ToString(), (obj as FencedCodeBlock)?.Info)).WriteLine("</code></pre></div>");
        }
    }

    /// <summary>Wide tables scroll on their own, not the page.</summary>
    private sealed class ScrollingTableRenderer : HtmlTableRenderer
    {
        protected override void Write(HtmlRenderer renderer, Table table)
        {
            renderer.WriteLine("<div class=\"scroll\" tabindex=\"0\">");
            base.Write(renderer, table);
            renderer.WriteLine("</div>");
        }
    }
}
