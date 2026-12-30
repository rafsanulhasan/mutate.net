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
            if (Lines().Match(glob) is { Success: true } match)
            {
                if (Lines().IsMatch(match.Groups["glob"].Value) || Column().IsMatch(match.Groups["glob"].Value))
                {
                    error = $"--mutate {pattern}: give lines without columns, such as {FileOf(glob)}:{First().Match(glob).Groups[1].Value}-{match.Groups["first"].Value}.";
                    return null;
                }

                if (!int.TryParse(match.Groups["first"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int first)
                    || !int.TryParse(match.Groups["last"] is { Success: true } end ? end.Value : match.Groups["first"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int last)
                    || first < 1 || last < first)
                {
                    error = $"--mutate {pattern}: lines start at 1, and the first comes before the last.";
                    return null;
                }

                glob = match.Groups["glob"].Value;
                lines[excludes].Add(new FileLines(glob, first, last));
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

    private static string FileOf(string glob) => glob[..First().Match(glob).Index];

    [GeneratedRegex(@"^(?<glob>.+):(?<first>\d+)(-(?<last>\d+))?$", RegexOptions.CultureInvariant)]
    private static partial Regex Lines();

    /// <summary>What is left of StrykerJS's <c>file:1:2-3:4</c> without its last number.</summary>
    [GeneratedRegex(@":\d+:\d+-\d+$", RegexOptions.CultureInvariant)]
    private static partial Regex Column();

    [GeneratedRegex(@":(\d+)", RegexOptions.CultureInvariant)]
    private static partial Regex First();
}
