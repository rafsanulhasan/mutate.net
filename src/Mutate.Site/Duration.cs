using System.Globalization;
using System.Text.RegularExpressions;

namespace MutateNet.Site;

/// <summary>Times as the docs write them.</summary>
internal static partial class Duration
{
    public static bool TryParse(string text, out double seconds)
    {
        Match match = Pattern().Match(text);
        seconds = (Part(match, "h") * 3600) + (Part(match, "min") * 60) + Part(match, "s");
        return match.Success;
    }

    /// <summary>The time without what stands behind it, such as the range of the runs.</summary>
    public static string Trim(string text) => Pattern().Match(text).Value.Trim();

    private static double Part(Match match, string unit) =>
        match.Groups[unit] is { Success: true } group ? double.Parse(group.ValueSpan, CultureInfo.InvariantCulture) : 0;

    [GeneratedRegex(@"^(?=\d)(?:(?<h>\d+) h ?)?(?:(?<min>\d+) min ?)?(?:(?<s>\d+(?:\.\d+)?) s)?(?<=[a-z ])")]
    private static partial Regex Pattern();
}
