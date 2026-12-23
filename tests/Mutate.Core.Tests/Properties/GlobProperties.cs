using CsCheck;

namespace MutateNet.Core.Tests.Properties;

public sealed class GlobProperties
{
    private static readonly Gen<string> s_path = Gen.Char["aAb./"].Array[0, 8].Select(c => new string(c));

    private static readonly Gen<string> s_pattern = Gen.OneOf("a", "B", ".", "/", "*", "**", "**/", "?").Array[0, 6].Select(string.Concat);

    /// <summary>The definition, tried out one character at a time.</summary>
    private static bool Matches(ReadOnlySpan<char> pattern, ReadOnlySpan<char> path)
    {
        if (pattern.IsEmpty)
        {
            return path.IsEmpty;
        }

        if (pattern.StartsWith("**/"))
        {
            // No folder, or any number of them.
            ReadOnlySpan<char> rest = pattern[3..];
            for (int i = 0; i < path.Length; i++)
            {
                if (path[i] == '/' && Matches(rest, path[(i + 1)..]))
                {
                    return true;
                }
            }

            return Matches(rest, path);
        }

        if (pattern[0] == '*')
        {
            bool folders = pattern.StartsWith("**");
            ReadOnlySpan<char> rest = pattern[(folders ? 2 : 1)..];
            for (int i = 0; i <= path.Length; i++)
            {
                if (Matches(rest, path[i..]))
                {
                    return true;
                }

                if (!folders && i < path.Length && path[i] == '/')
                {
                    return false;
                }
            }

            return false;
        }

        return !path.IsEmpty
            && (pattern[0] == '?' ? path[0] != '/' : char.ToUpperInvariant(pattern[0]) == char.ToUpperInvariant(path[0]))
            && Matches(pattern[1..], path[1..]);
    }

    private static string WithoutDot(string text) => text.StartsWith("./", StringComparison.Ordinal) ? text[2..] : text;

    [Fact]
    public void A_glob_matches_what_its_definition_says() =>
        Gen.Select(s_pattern, s_path).Sample(
            (pattern, path) => new Glob(pattern).IsMatch(path) == Matches(WithoutDot(pattern), WithoutDot(path)),
            iter: 2000);

    [Fact]
    public void Either_slash_separates_folders() =>
        Gen.Select(s_pattern, s_path).Sample(
            (pattern, path) => new Glob(pattern).IsMatch(path) == new Glob(pattern.Replace('/', '\\')).IsMatch(path.Replace('/', '\\')),
            iter: 500);
}
