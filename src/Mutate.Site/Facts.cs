using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace MutateNet.Site;

/// <summary>What the landing page says about mutate.net, read from the README and the docs: version, tagline, languages and speed.</summary>
internal static partial class Facts
{
    private const string Readme = "README.md", Tool = "Tool", Killed = "Killed", Mutants = "Mutants", Ours = "mutate.net", Mutato = "Mutato", Stryker = "Stryker.NET";

    public static Dictionary<string, string> Read(string root)
    {
        string readme = File.ReadAllText(Path.Combine(root, Readme));
        return new Dictionary<string, string>
        {
            ["version"] = Find(Version(), readme, "the newest release (\"Status: … is the newest release\")"),
            ["tagline"] = WebUtility.HtmlEncode(Find(Tagline(), readme, "the tagline, in bold under the title")),
            ["languages"] = Languages(root),
            ["speed-calculator"] = Speed(root, "Calculator", 0),
            ["speed-bank"] = Speed(root, "Bank", 1),
            ["speed-itself"] = SpeedOnItself(root),
        };
    }

    private static string Find(Regex pattern, string text, string what) =>
        pattern.Match(text) is { Success: true } match ? match.Groups[1].Value : throw new SiteException($"{Readme} does not say {what}");

    private static string Languages(string root)
    {
        StringBuilder html = new();
        foreach (MarkdownTable.Row row in MarkdownTable.Rows(root, Readme, "Language", "Mutators", "Of them"))
        {
            bool experimental = row["Of them"].StartsWith("experimental", StringComparison.Ordinal);
            html.Append(CultureInfo.InvariantCulture, $"<li{(experimental ? " class=\"experimental\"" : "")}><b>{WebUtility.HtmlEncode(row["Language"])}</b><span>{row["Mutators"]} mutators</span></li>\n");
        }

        return html.ToString();
    }

    /// <summary>The three .NET tools on a sample in C# and in F#, with its unit and integration tests. The tables with Stryker.NET only say the language: <paramref name="table"/> is which of them has the sample.</summary>
    private static string Speed(string root, string sample, int table)
    {
        const string file = "docs/benchmarks.md", project = "Project and tests", language = "Language", first = "First run", wall = "Wall time";
        MarkdownTable.Row[] nextToMutato = MarkdownTable.Rows(root, file, project, Tool, Killed, Mutants, first);
        MarkdownTable.Row[] nextToStryker = MarkdownTable.Rows(root, file, language, Tool, Killed, Mutants, wall);
        Run CSharp(string tool) => Read(nextToMutato, project, $"{sample}, C#, unit and integration", tool, first);
        Run FSharp(string tool) => Read(nextToMutato, project, $"{sample}, F#, unit and integration", tool, first);
        return Bars("C#", CSharp(Ours), CSharp(Mutato), Read(nextToStryker, language, "C#", Stryker, wall, table)) + Bars("F#", FSharp(Ours), FSharp(Mutato), null);
    }

    private static Run Read(MarkdownTable.Row[] rows, string column, string name, string tool, string time, int skip = 0)
    {
        MarkdownTable.Row row = rows.Where(r => r[column] == name && r[Tool].StartsWith(tool, StringComparison.Ordinal)).ElementAtOrDefault(skip);
        return row.Exists ? new Run(row[time], row.Seconds(time), row[Killed], row[Mutants]) : throw new SiteException($"docs/benchmarks.md has no row for {tool} on {name}");
    }

    private static string SpeedOnItself(string root)
    {
        MarkdownTable.Row[] rows = MarkdownTable.Rows(root, "docs/comparison.md", "", Ours, Stryker, Mutato);
        MarkdownTable.Row Named(string name) => rows.FirstOrDefault(r => r[""].StartsWith(name, StringComparison.Ordinal)) is { Exists: true } row
            ? row
            : throw new SiteException($"docs/comparison.md has no row \"{name}\" for mutate.net's own code");
        MarkdownTable.Row time = Named("Time"), killed = Named(Killed);
        Run Of(string tool) => killed[tool].Split(" of ") is [var some, var all]
            ? new Run(time[tool], time.Seconds(tool), some, all)
            : throw new SiteException($"docs/comparison.md: \"{killed[tool]}\" is not \"killed of mutants\"");
        return Bars("C#", Of(Ours), Of(Mutato), Of(Stryker));
    }

    /// <summary>A bar for each tool, the longest one over the whole width. Rows where another tool wins are shown like all others.</summary>
    private static string Bars(string language, Run ours, Run mutato, Run? stryker)
    {
        double longest = new[] { ours, mutato, stryker ?? ours }.Max(r => r.Seconds);
        string Bar(string tool, string kind, Run run) => string.Create(
            CultureInfo.InvariantCulture,
            $"<div class=\"bar {kind}\"><span>{tool}</span><i><u style=\"width:{run.Seconds / longest * 100:0.#}%\"></u></i><em>{Duration.Trim(run.Time)}</em><em>{run.Killed}/{run.Mutants}</em></div>");
        return $"<li><b>{language}</b>{Bar(Ours, "ours", ours)}{Bar(Mutato, "theirs", mutato)}"
            + (stryker is null ? $"<div class=\"bar none\"><span>{Stryker}</span><em>does not mutate F#</em></div>" : Bar(Stryker, "theirs", stryker))
            + "</li>\n";
    }

    [GeneratedRegex(@"Status: (\S+) is the newest release")]
    private static partial Regex Version();

    [GeneratedRegex(@"^\*\*(.+)\*\*\r?$", RegexOptions.Multiline)]
    private static partial Regex Tagline();

    /// <summary>What a tool did in one run, in the words of the docs.</summary>
    private sealed record Run(string Time, double Seconds, string Killed, string Mutants);
}
