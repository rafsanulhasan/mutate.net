using System.Text;
using System.Text.RegularExpressions;

namespace MutateNet.Core;

/// <summary>
/// A small glob matcher for relative paths: <c>**</c> matches any number of folders, <c>*</c> anything
/// inside one segment and <c>?</c> one character. Paths are compared with forward slashes, ignoring case.
/// </summary>
public sealed class Glob
{
    private readonly Regex _regex;

    /// <summary>Compiles a pattern.</summary>
    public Glob(string pattern)
    {
        ArgumentNullException.ThrowIfNull(pattern);
        Pattern = pattern;
        _regex = new Regex(ToRegex(Normalize(pattern)), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);
    }

    /// <summary>The pattern as given.</summary>
    public string Pattern { get; }

    /// <summary>True when the relative path matches.</summary>
    public bool IsMatch(string relativePath) => _regex.IsMatch(Normalize(relativePath));

    /// <summary>Uses forward slashes and drops a leading <c>./</c>.</summary>
    public static string Normalize(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        string normalized = path.Replace('\\', '/');
        return normalized.StartsWith("./", StringComparison.Ordinal) ? normalized[2..] : normalized;
    }

    private static string ToRegex(string pattern)
    {
        var builder = new StringBuilder("^");
        for (int i = 0; i < pattern.Length; i++)
        {
            char c = pattern[i];
            if (c == '*' && i + 1 < pattern.Length && pattern[i + 1] == '*')
            {
                bool slashFollows = i + 2 < pattern.Length && pattern[i + 2] == '/';
                builder.Append(slashFollows ? "(?:.*/)?" : ".*");
                i += slashFollows ? 2 : 1;
            }
            else if (c == '*')
            {
                builder.Append("[^/]*");
            }
            else if (c == '?')
            {
                builder.Append("[^/]");
            }
            else
            {
                builder.Append(Regex.Escape(c.ToString()));
            }
        }

        return builder.Append('$').ToString();
    }
}
