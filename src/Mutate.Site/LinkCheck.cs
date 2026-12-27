using System.Net;
using System.Text.RegularExpressions;

namespace MutateNet.Site;

/// <summary>Checks the finished pages: every address inside the site exists, with its anchor.</summary>
internal static partial class LinkCheck
{
    public static IReadOnlyList<string> Run(IReadOnlyDictionary<string, string> pages, Func<string, bool> fileExists)
    {
        Dictionary<string, HashSet<string>> anchors = pages.ToDictionary(p => p.Key, p => Ids().Matches(p.Value).Select(m => WebUtility.HtmlDecode(m.Groups[1].Value)).ToHashSet());
        List<string> problems = [];
        foreach ((string path, string html) in pages)
        {
            foreach (string link in Addresses().Matches(html).Select(m => WebUtility.HtmlDecode(m.Groups[1].Value)).Where(l => !HasScheme().IsMatch(l)).Distinct())
            {
                string[] parts = link.Split('#', 2);
                string target = new Uri(new Uri("http://site/" + path), parts[0]).AbsolutePath[1..];
                target = target.Length == 0 || target.EndsWith('/') ? target + "index.html" : target;
                if (!anchors.TryGetValue(target, out HashSet<string>? ids))
                {
                    if (!fileExists(target))
                    {
                        problems.Add($"{path}: {link} leads nowhere");
                    }
                }
                else if (parts.Length == 2 && !ids.Contains(Uri.UnescapeDataString(parts[1])))
                {
                    problems.Add($"{path}: {link} leads to an anchor that is not there");
                }
            }
        }

        return problems;
    }

    [GeneratedRegex("""\sid="([^"]*)">?""")]
    private static partial Regex Ids();

    [GeneratedRegex("""\s(?:href|src)="([^"]*)">?""")]
    private static partial Regex Addresses();

    [GeneratedRegex("^[a-z]+:")]
    private static partial Regex HasScheme();
}
