namespace MutateNet.Core;

/// <summary>The <c>Scope</c> and <c>Target</c> of an attribute that leaves out the mutants of something else than what it stands on, as .NET's SuppressMessage has them.</summary>
internal static class GlobalSuppression
{
    /// <summary>What is wrong with them; null when they fit together.</summary>
    public static string? Check(string form, string? scope, string? target)
    {
        string? kinds = scope?.ToLowerInvariant() switch
        {
            "namespace" or "namespaceanddescendants" => "N",
            "type" => "T",
            "member" => "MPFE",
            _ => null,
        };
        if (target is null)
        {
            return $"{form}: Scope needs a Target, such as \"~T:Bank.Domain.Money\".";
        }

        if (kinds is null)
        {
            return $"{form}: Scope = \"{scope}\" is none of namespace, namespaceanddescendants, type and member.";
        }

        string id = IdOf(target);
        return id.Length > 2 && id[1] == ':' && kinds.Contains(id[0], StringComparison.Ordinal)
            ? null
            : $"{form}: the Target of Scope = \"{scope}\" starts with {string.Join(" or ", kinds.Select(k => $"~{k}:"))}, not \"{target}\".";
    }

    /// <summary>The documentation id of a target.</summary>
    public static string IdOf(string target) => target.TrimStart('~');

    /// <summary>What to say about a target that the project does not have.</summary>
    public static string NotFound(string form, string target) => $"{form}: there is no \"{target}\" in this project, so it leaves nothing out.";
}
