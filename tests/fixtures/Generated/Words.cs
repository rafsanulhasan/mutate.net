using System.Text.RegularExpressions;

namespace Generated;

/// <summary>Uses the in-box Regex source generator.</summary>
public static partial class Words
{
    [GeneratedRegex("^[a-z]+$")]
    private static partial Regex LowerWord();

    public static bool IsLowerWord(string text) => LowerWord().IsMatch(text);
}
