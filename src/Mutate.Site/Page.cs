namespace MutateNet.Site;

/// <summary>A page of the documentation, and the Markdown it is made from.</summary>
public sealed record Page(string Group, string Source, string? Section, string Path, string Title, MarkdownPage Content);
