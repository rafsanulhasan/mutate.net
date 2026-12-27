using System.Text.RegularExpressions;

namespace MutateNet.Site;

/// <summary>An HTML file of <c>site/</c> with <c>{{names}}</c> in it.</summary>
internal static partial class Template
{
    /// <summary>Fills in the values. They are HTML already.</summary>
    public static string Fill(string file, IReadOnlyDictionary<string, string> values)
    {
        List<string> unknown = [];
        string html = Name().Replace(File.ReadAllText(file), match =>
        {
            string name = match.Groups[1].Value;
            if (values.TryGetValue(name, out string? value))
            {
                return value;
            }

            unknown.Add($"{file}: nothing is called {match.Value}");
            return match.Value;
        });
        return unknown.Count == 0 ? html : throw new SiteException(unknown);
    }

    [GeneratedRegex(@"\{\{([\w-]+)\}\}")]
    private static partial Regex Name();
}
