using System.Text.Json;

namespace MutateNet.Site;

/// <summary><c>site/site.json</c>: where the site lives, and which Markdown files are its pages, in the order of the menu.</summary>
/// <param name="Url">The public address, with a slash at the end.</param>
/// <param name="Repository">The address of the repository on GitHub.</param>
/// <param name="Branch">The branch that links to files outside the site point to.</param>
/// <param name="Groups">The groups of the documentation's menu.</param>
/// <param name="Exclude">Files in <c>docs/</c> that are not pages; links to them go to GitHub.</param>
public sealed record SiteSettings(string Url, string Repository, string Branch, IReadOnlyList<PageGroup> Groups, IReadOnlyList<string> Exclude)
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        ReadCommentHandling = JsonCommentHandling.Skip,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
    };

    public static SiteSettings Load(string file)
    {
        try
        {
            return JsonSerializer.Deserialize<SiteSettings>(File.ReadAllText(file), Options) ?? throw new SiteException($"{file}: empty");
        }
        catch (JsonException e)
        {
            throw new SiteException($"{file}: {e.Message}");
        }
    }
}

public sealed record PageGroup(string Title, IReadOnlyList<PageEntry> Pages);

/// <param name="Source">A Markdown file, relative to the repository, or <c>folder/*.md</c> for all of a folder, newest name first.</param>
/// <param name="Section">Only this <c>##</c> section of the file.</param>
/// <param name="Path">The page's address, when it does not follow from the source.</param>
/// <param name="Title">The name in the menu, when the heading is too long for it.</param>
public sealed record PageEntry(string Source, string? Section = null, string? Path = null, string? Title = null);
