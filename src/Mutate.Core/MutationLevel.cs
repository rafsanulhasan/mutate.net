namespace MutateNet.Core;

/// <summary>
/// Stryker.NET's mutation levels (<c>--mutation-level</c>): each level runs the mutators of the levels before it and
/// adds more. An alternative to <see cref="MutatorProfile"/> for people used to Stryker.NET.
/// </summary>
public enum MutationLevel
{
    /// <summary>Binary operators (arithmetic, equality, relational, logical, bitwise), patterns, block removal and <c>??</c>.</summary>
    Basic,

    /// <summary>Adds assignments, booleans, unary operators, <c>checked</c>, conditionals, initializers, LINQ, statements, string literals and <c>ConfigureAwait</c>.</summary>
    Standard,

    /// <summary>Adds math, regex, string-method and collection-expression mutators, and the <see cref="MutatorProfile.Strong"/> profile.</summary>
    Advanced,

    /// <summary>Every mutator, the <see cref="MutatorProfile.All"/> profile.</summary>
    Complete,
}

/// <summary>Parses mutation levels and places each mutator in one.</summary>
public static class MutationLevels
{
    /// <summary>The level names, as the command line and mutate.json spell them (case does not matter).</summary>
    public static IReadOnlyList<string> Names { get; } = ["Basic", "Standard", "Advanced", "Complete"];

    // Default-profile mutators Stryker.NET runs only from Advanced on: its Math, Regex, StringMethod and
    // CollectionExpression mutators.
    private static readonly string[] s_advancedPrefixes =
    [
        "math.", "regex.", "initializer.collection-expression-", "initializer.empty-collection-expression-",
    ];

    // Default-profile string mutators that Stryker.NET's String, StringEmpty and InterpolatedString mutators (Standard) make.
    private static readonly HashSet<string> s_standardStrings = new(StringComparer.Ordinal)
    {
        "string.to-empty", "string.empty-to-filled", "string.empty-field-to-filled", "string.interpolated-to-empty",
        "string.isnullor-to-null-check", "string.isnullorempty-to-empty-check", "string.isnullorwhitespace-to-blank-check",
        "string.isnullorwhitespace-to-isnullorempty",
    };

    // Default-profile groups that Stryker.NET's Basic mutators (BinaryExpression, BinaryPattern, RelationalPattern,
    // IsPatternExpression, Block, NullCoalescingExpression) cover.
    private static readonly string[] s_basicPrefixes = ["arith.", "eq.", "rel.", "logic.", "bit.", "pattern.", "block.", "null."];

    /// <summary>Parses a level name (case-insensitive); null when it is not one.</summary>
    public static MutationLevel? Parse(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        "basic" => MutationLevel.Basic,
        "standard" => MutationLevel.Standard,
        "advanced" => MutationLevel.Advanced,
        "complete" => MutationLevel.Complete,
        _ => null,
    };

    /// <summary>The level that first runs <paramref name="descriptor"/>.</summary>
    public static MutationLevel Of(MutatorDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        // An IL mutator belongs where its source counterpart does.
        string id = descriptor.Id.StartsWith("il.", StringComparison.Ordinal) ? descriptor.Id[3..] : descriptor.Id;
        return descriptor.Profile switch
        {
            MutatorProfile.All => MutationLevel.Complete,
            MutatorProfile.Strong => MutationLevel.Advanced,
            _ when s_advancedPrefixes.Any(p => id.StartsWith(p, StringComparison.Ordinal)) => MutationLevel.Advanced,
            _ when id.StartsWith("string.", StringComparison.Ordinal) => s_standardStrings.Contains(id) ? MutationLevel.Standard : MutationLevel.Advanced,
            _ when s_basicPrefixes.Any(p => id.StartsWith(p, StringComparison.Ordinal)) => MutationLevel.Basic,
            _ => MutationLevel.Standard,
        };
    }
}
