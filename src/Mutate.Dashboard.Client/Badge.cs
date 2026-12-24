using System.Globalization;
using System.Net;

namespace MutateNet.Dashboard;

/// <summary>A shields.io-style SVG badge with the mutation score.</summary>
public static class Badge
{
    /// <summary>Green: the score is at or above the high threshold.</summary>
    public const string Good = "#4c1";

    /// <summary>Orange: between the thresholds.</summary>
    public const string Warning = "#fe7d37";

    /// <summary>Red: below the low threshold.</summary>
    public const string Bad = "#e05d44";

    /// <summary>Grey: no report, or no valid mutants.</summary>
    public const string Unknown = "#9f9f9f";

    /// <summary>The colour for a score.</summary>
    public static string Color(double? score, double high, double low) =>
        score is not { } s ? Unknown : s >= high ? Good : s >= low ? Warning : Bad;

    /// <summary>The style of a score on the pages, whose colours are darker than a badge's to be readable as text.</summary>
    public static string Level(double? score, double high, double low) =>
        score is not { } s ? "unknown" : s >= high ? "good" : s >= low ? "fair" : "poor";

    /// <summary>The badge text for a score: one decimal, or "unknown".</summary>
    public static string Text(double? score) =>
        score is { } s ? s.ToString("0.0", CultureInfo.InvariantCulture) + "%" : "unknown";

    /// <summary>Renders the badge.</summary>
    public static string Svg(double? score, double high, double low, string label = "mutation score")
    {
        string value = Text(score);
        string color = Color(score, high, low);
        int labelWidth = Width(label);
        int valueWidth = Width(value);
        int width = labelWidth + valueWidth;
        string l = WebUtility.HtmlEncode(label);
        string v = WebUtility.HtmlEncode(value);
        return string.Create(CultureInfo.InvariantCulture, $"""
            <svg xmlns="http://www.w3.org/2000/svg" width="{width}" height="20" role="img" aria-label="{l}: {v}"><title>{l}: {v}</title>
            <linearGradient id="s" x2="0" y2="100%"><stop offset="0" stop-color="#bbb" stop-opacity=".1"/><stop offset="1" stop-opacity=".1"/></linearGradient>
            <clipPath id="r"><rect width="{width}" height="20" rx="3" fill="#fff"/></clipPath>
            <g clip-path="url(#r)"><rect width="{labelWidth}" height="20" fill="#555"/><rect x="{labelWidth}" width="{valueWidth}" height="20" fill="{color}"/><rect width="{width}" height="20" fill="url(#s)"/></g>
            <g fill="#fff" text-anchor="middle" font-family="Verdana,Geneva,DejaVu Sans,sans-serif" font-size="11">
            <text x="{labelWidth / 2.0:0.#}" y="15" fill="#010101" fill-opacity=".3">{l}</text><text x="{labelWidth / 2.0:0.#}" y="14">{l}</text>
            <text x="{labelWidth + (valueWidth / 2.0):0.#}" y="15" fill="#010101" fill-opacity=".3">{v}</text><text x="{labelWidth + (valueWidth / 2.0):0.#}" y="14">{v}</text>
            </g></svg>
            """);
    }

    // Verdana 11px averages a little under 7 px per character; 10 px of padding on each side.
    private static int Width(string text) => (int)Math.Ceiling(text.Length * 6.8) + 12;
}
