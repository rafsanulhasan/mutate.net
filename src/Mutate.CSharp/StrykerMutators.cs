namespace MutateNet.CSharp;

/// <summary>Stryker.NET's names of mutators, and what they are here.</summary>
public static class StrykerMutators
{
    // Stryker.NET mutator names (enum names or display names, any case) and the mutate.net ids or groups they cover.
    private static readonly Dictionary<string, string[]> s_mutators = new(StringComparer.Ordinal)
    {
        ["statement"] = ["statement.*"],
        ["arithmetic"] = ["arith.*"],
        ["block"] = ["block.*"],
        ["equality"] =
        [
            "eq.*", "rel.*", "pattern.negate", "pattern.remove-not", "pattern.lt-to-le", "pattern.lt-to-ge", "pattern.le-to-lt",
            "pattern.le-to-gt", "pattern.gt-to-ge", "pattern.gt-to-le", "pattern.ge-to-gt", "pattern.ge-to-lt",
        ],
        ["boolean"] = ["bool.*"],
        ["logical"] = ["logic.*", "pattern.or-to-and", "pattern.and-to-or"],
        ["assignment"] = ["assign.*"],
        ["unary"] = ["unary.remove-negate", "unary.plus-to-minus", "unary.remove-bitwise-not"],
        ["update"] = ["unary.postdec-to-postinc", "unary.postinc-to-postdec", "unary.predec-to-preinc", "unary.preinc-to-predec"],
        ["checked"] = ["checked.*"],
        ["linq"] = ["linq.*"],
        ["string"] =
        [
            "string.to-empty", "string.empty-to-filled", "string.empty-field-to-filled", "string.interpolated-to-empty",
            "string.isnullor-to-null-check", "string.isnullorempty-to-empty-check", "string.isnullorwhitespace-to-isnullorempty",
            "string.isnullorwhitespace-to-blank-check",
        ],
        ["stringmethod"] = ["@stringmethods"],
        ["bitwise"] = ["bit.*"],
        ["initializer"] = ["initializer.*"],
        ["arraycreation"] = ["initializer.array-to-empty"],
        ["collectionexpression"] = ["initializer.collection-expression-to-empty", "initializer.empty-collection-expression-to-default"],
        ["regex"] = ["regex.*"],
        ["nullcoalescing"] = ["null.*", "assign.coalesce-to-plain"],
        ["math"] = ["math.*"],
        ["conditional"] = ["conditional.*"],
        ["negateconditional"] = ["conditional.negate"],
    };

    // What a display name may add to the enum name.
    private static readonly string[] s_suffixes =
        ["operators", "operator", "mutators", "mutator", "mutations", "mutation", "expressions", "expression", "literals", "literal", "statements", "methods", "method"];

    /// <summary>Maps one name, as in ignore-mutations or a comment, to the ids and groups here; empty when there is no counterpart.</summary>
    public static IReadOnlyList<string> Map(string strykerName)
    {
        // "linq.FirstOrDefault": one LINQ method.
        if (strykerName.Split('.', 2) is [string group, string name] && Normalize(group) == "linq")
        {
            string method = name.Trim().ToLowerInvariant();
            return [.. MutationEngine.Mutators
                .Select(m => m.Id)
                .Where(id => id.StartsWith($"linq.{method}-to-", StringComparison.Ordinal) || id == $"linq.remove-{method}")];
        }

        // Display names that do not reduce to the enum name.
        string key = Normalize(strykerName) switch
        {
            "removestatement" or "removestatements" => "statement",
            "negate" => "unary",
            "increment" or "decrement" => "update",
            "stringmethods" => "stringmethod",
            "collectionexpressions" => "collectionexpression",
            string other => other,
        };
        while (!s_mutators.ContainsKey(key) && s_suffixes.Where(s => key.EndsWith(s, StringComparison.Ordinal)).ToArray() is [string suffix])
        {
            key = key[..^suffix.Length];
        }

        if (!s_mutators.TryGetValue(key, out string[]? patterns))
        {
            return [];
        }

        if (patterns is ["@stringmethods"])
        {
            string[] literals = s_mutators["string"];
            return [.. MutationEngine.Mutators.Select(m => m.Id).Where(id => id.StartsWith("string.", StringComparison.Ordinal) && !literals.Contains(id))];
        }

        return patterns;
    }

    private static string Normalize(string name) =>
        new([.. name.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant)]);
}
