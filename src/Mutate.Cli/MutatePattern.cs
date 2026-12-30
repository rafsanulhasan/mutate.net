using System.Globalization;
using System.Text.RegularExpressions;
using MutateNet.Core;

namespace MutateNet.Cli;

/// <summary>
/// The patterns of <c>--mutate</c>: a glob, <c>!</c> in front to leave files out, and lines at the end, such as
/// <c>Domain/Money.cs:10-40</c>.
/// </summary>
internal static partial class MutatePattern
{
    /// <summary>The filter's files and lines; null, with the reason, when the lines of a pattern are wrong.</summary>
    public static MutationFilter? Parse(IEnumerable<string> patterns, out string? error)
    {
        var files = new Dictionary<bool, List<string>> { [false] = [], [true] = [] };
        var whole = new Dictionary<bool, HashSet<string>> { [false] = new(StringComparer.Ordinal), [true] = new(StringComparer.Ordinal) };
        var lines = new Dictionary<bool, List<FileLines>> { [false] = [], [true] = [] };
        foreach (string pattern in patterns)
        {
            bool excludes = pattern.StartsWith('!');
            string glob = excludes ? pattern[1..] : pattern;
            if (Columns().Match(glob) is { Success: true } place)
            {
                string end = place.Groups["last"] is { Success: true } last ? "-" + last.Value : "";
                error = $"--mutate {pattern}: give lines without columns, such as {place.Groups["glob"].Value}:{place.Groups["first"].Value}{end}.";
                return null;
            }

            if (Lines().Match(glob) is { Success: true } match)
            {
                if (!int.TryParse(match.Groups["first"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int first)
                    || !int.TryParse(match.Groups["last"] is { Success: true } last ? last.Value : match.Groups["first"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int to)
                    || first < 1 || to < first)
                {
                    error = $"--mutate {pattern}: lines start at 1, and the first comes before the last.";
                    return null;
                }

                glob = match.Groups["glob"].Value;
                lines[excludes].Add(new FileLines(glob, first, to));
            }
            else
            {
                whole[excludes].Add(glob);
            }

            files[excludes].Add(glob);
        }

        error = null;
        return new MutationFilter
        {
            IncludeFiles = [.. files[false].Distinct(StringComparer.Ordinal)],
            ExcludeFiles = [.. files[true].Where(whole[true].Contains)],

            // A file given both ways is given as a whole.
            IncludeLines = [.. lines[false].Where(l => !whole[false].Contains(l.Pattern)).Distinct()],
            ExcludeLines = [.. lines[true].Where(l => !whole[true].Contains(l.Pattern)).Distinct()],
        };
    }

    [GeneratedRegex(@"^(?<glob>.+):(?<first>\d+)(-(?<last>\d+))?$", RegexOptions.CultureInvariant)]
    private static partial Regex Lines();

    /// <summary>StrykerJS's <c>file:1:2-3:4</c>.</summary>
    [GeneratedRegex(@"^(?<glob>.+?):(?<first>\d+):\d+(-(?<last>\d+)(:\d+)?)?$", RegexOptions.CultureInvariant)]
    private static partial Regex Columns();
}
