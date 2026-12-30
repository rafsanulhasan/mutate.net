using System.Text.RegularExpressions;

namespace MutateNet.Core;

/// <summary>
/// A pattern of <see cref="MutationFilter.IgnoreMethods"/>: a method's name, with as much of what stands in front of it as wanted. <c>*</c> stands for
/// anything but a dot, case does not matter, and <c>Name.ctor</c> is a constructor.
/// </summary>
internal sealed class MethodPattern(string pattern)
{
    private readonly Regex _regex = new(
        $@"^(?:[^.]*\.)*{Regex.Escape(pattern).Replace(@"\*", "[^.]*", StringComparison.Ordinal)}(?:<[^>]*>)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public string Pattern => pattern;

    /// <summary>True for the code of a call without its arguments, such as <c>_log.Info</c>.</summary>
    public bool IsMatch(string call) => _regex.IsMatch(call);

    /// <summary>What the report says about a mutant that the pattern leaves out.</summary>
    public static string Reason(string pattern) => $"Left out by ignoreMethods: {pattern}.";
}
