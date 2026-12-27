using Markdig;
using Markdig.Extensions.AutoIdentifiers;
using Markdig.Renderers.Html;
using Markdig.Syntax;

namespace MutateNet.Site;

/// <summary>A Markdown file, with the heading anchors GitHub gives it.</summary>
public sealed class MarkdownFile
{
    internal static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
        .UsePipeTables().UseAutoLinks().UseTaskLists().UseEmphasisExtras().UseAutoIdentifiers(AutoIdentifierOptions.GitHub).Build();

    private readonly MarkdownDocument _document;

    public MarkdownFile(string text)
    {
        _document = Markdig.Markdown.Parse(text, Pipeline);
        Anchors = _document.OfType<HeadingBlock>().Select(h => h.GetAttributes().Id!).ToHashSet(StringComparer.Ordinal);
    }

    public IReadOnlySet<string> Anchors { get; }

    /// <summary>The whole file, or one <c>##</c> section of it, whose headings move up a level; null when there is no such section.</summary>
    public MarkdownPage? Page(string? section)
    {
        if (section is null)
        {
            return new MarkdownPage([.. _document], 0);
        }

        List<Block> blocks = [.. _document.SkipWhile(b => !(b is HeadingBlock { Level: 2 } h && MarkdownPage.Text(h) == section))];
        return blocks.Count == 0 ? null : new MarkdownPage([blocks[0], .. blocks.Skip(1).TakeWhile(b => b is not HeadingBlock { Level: <= 2 })], 1);
    }
}
