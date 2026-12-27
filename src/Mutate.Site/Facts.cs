using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace MutateNet.Site;

/// <summary>What the landing page says about mutate.net, read from the README and the docs: version, tagline, languages and speed.</summary>
internal static partial class Facts
{
    private const string Readme = "README.md";

    public static Dictionary<string, string> Read(string root)
    {
        string readme = File.ReadAllText(Path.Combine(root, Readme));
        return new Dictionary<string, string>
        {
            ["version"] = Find(Version(), readme, "the newest release (\"Status: … is the newest release\")"),
            ["tagline"] = WebUtility.HtmlEncode(Find(Tagline(), readme, "the tagline, in bold under the title")),
            ["languages"] = Languages(root),
            ["speed-calculator"] = Speed(root, "Calculator, "),
            ["speed-bank"] = Speed(root, "Bank, "),
            ["speed-mutato"] = SpeedNextToMutato(root),
        };
    }

    private static string Find(Regex pattern, string text, string what) =>
        pattern.Match(text) is { Success: true } match ? match.Groups[1].Value : throw new SiteException($"{Readme} does not say {what}");

    private static string Languages(string root)
    {
        StringBuilder html = new();
        foreach (MarkdownTable.Row row in MarkdownTable.Find(root, Readme, "Language", "Mutators", "Of them").Rows)
        {
            bool experimental = row["Of them"].StartsWith("experimental", StringComparison.Ordinal);
            html.Append(CultureInfo.InvariantCulture, $"<li{(experimental ? " class=\"experimental\"" : "")}><b>{WebUtility.HtmlEncode(row["Language"])}</b><span>{row["Mutators"]} mutators</span></li>\n");
        }

        return html.ToString();
    }

    private static string Speed(string root, string sample)
    {
        StringBuilder html = new();
        foreach (MarkdownTable.Row row in MarkdownTable.Find(root, "docs/comparison.md", "Sample", "Other tool", "mutate.net", "Other tool's time").Rows
            .Where(r => r["Sample"].StartsWith(sample, StringComparison.Ordinal)))
        {
            // "Gremlins 0.9.2, --test-memory-limit 1G" is Gremlins here; the docs have the rest.
            string tool = row["Other tool"].Split(' ')[0];
            AddBars(html, row["Sample"][sample.Length..], (row["mutate.net"], row.Seconds("mutate.net")), tool, (row["Other tool's time"], row.Seconds("Other tool's time")));
        }

        return html.ToString();
    }

    private static string SpeedNextToMutato(string root)
    {
        const string time = "First run (3 runs)";
        StringBuilder html = new();
        foreach (IGrouping<string, MarkdownTable.Row> project in MarkdownTable.Find(root, "docs/benchmarks.md", "Project and tests", "Tool", time).Rows.GroupBy(r => r["Project and tests"]))
        {
            MarkdownTable.Row[] runs = [.. project];
            if (runs is not [var ours, var theirs])
            {
                throw new SiteException($"docs/benchmarks.md: {project.Key} needs a row for mutate.net and one for Mutato");
            }

            AddBars(html, project.Key, (ours[time], ours.Seconds(time)), "Mutato", (theirs[time], theirs.Seconds(time)));
        }

        return html.ToString();
    }

    /// <summary>Two bars, the longer one over the whole width. Rows where the other tool wins are shown like all others.</summary>
    private static void AddBars(StringBuilder html, string project, (string Text, double Seconds) ours, string tool, (string Text, double Seconds) theirs)
    {
        double longest = Math.Max(ours.Seconds, theirs.Seconds);
        html.Append(CultureInfo.InvariantCulture, $"<li><b>{WebUtility.HtmlEncode(project)}</b>");
        foreach ((string name, (string text, double seconds), string kind) in new[] { ("mutate.net", ours, "ours"), (tool, theirs, "theirs") })
        {
            html.Append(CultureInfo.InvariantCulture, $"<div class=\"bar {kind}\"><span>{WebUtility.HtmlEncode(name)}</span><i><u style=\"width:{seconds / longest * 100:0.#}%\"></u></i><em>{Duration.Trim(text)}</em></div>");
        }

        html.Append("</li>\n");
    }

    [GeneratedRegex(@"Status: (\S+) is the newest release")]
    private static partial Regex Version();

    [GeneratedRegex(@"^\*\*(.+)\*\*\r?$", RegexOptions.Multiline)]
    private static partial Regex Tagline();
}
