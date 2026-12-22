namespace MutateNet.Core;

/// <summary>
/// How many mutators a run applies. Each profile includes the ones before it; the opt-in mutators of a stronger profile
/// find more weak tests at the cost of more mutants (and more equivalent ones).
/// </summary>
public enum MutatorProfile
{
    /// <summary>The standard mutators: what a run applies unless told otherwise.</summary>
    Default,

    /// <summary>
    /// Adds the full relational operator matrix, switch-arm and <c>with</c> removal, date and time sign, string
    /// comparison and culture swaps, optional-argument removal, type-driven return values, exception swaps and the
    /// 0 ↔ 1 constant replacements.
    /// </summary>
    Strong,

    /// <summary>Adds the noisiest mutators too: every numeric constant also becomes n + 1 and -n.</summary>
    All,
}

/// <summary>Parses and selects mutator profiles.</summary>
public static class MutatorProfiles
{
    /// <summary>The profile names, as the command line and mutate.json spell them.</summary>
    public static IReadOnlyList<string> Names { get; } = ["default", "strong", "all"];

    /// <summary>Parses a profile name (case-insensitive); null when it is not one.</summary>
    public static MutatorProfile? Parse(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        "default" or "standard" => MutatorProfile.Default,
        "strong" or "stronger" => MutatorProfile.Strong,
        "all" or "complete" => MutatorProfile.All,
        _ => null,
    };

    /// <summary>The name of a profile, as <see cref="Parse"/> reads it.</summary>
    public static string Name(MutatorProfile profile) => profile switch
    {
        MutatorProfile.Strong => "strong",
        MutatorProfile.All => "all",
        _ => "default",
    };

    /// <summary>True when <paramref name="pattern"/> (an id, <c>group.*</c> or <c>*</c>) matches <paramref name="mutatorId"/>.</summary>
    public static bool Matches(string pattern, string mutatorId)
    {
        ArgumentNullException.ThrowIfNull(pattern);
        ArgumentNullException.ThrowIfNull(mutatorId);
        if (pattern == "*")
        {
            return true;
        }

        return pattern.EndsWith(".*", StringComparison.Ordinal)
            ? mutatorId.StartsWith(pattern.AsSpan(0, pattern.Length - 1), StringComparison.Ordinal)
            : string.Equals(pattern, mutatorId, StringComparison.Ordinal);
    }

    /// <summary>
    /// True when <paramref name="descriptor"/> runs under <paramref name="filter"/>: it is not excluded, and either its
    /// profile is within the filter's profile (its level within the filter's <see cref="MutationFilter.Level"/>, when
    /// one is set) or an include pattern names it. One that <see cref="MutatorDescriptor.NeedsTestLibrary"/> runs only
    /// through an include pattern.
    /// </summary>
    public static bool IsEnabled(MutatorDescriptor descriptor, MutationFilter filter)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        ArgumentNullException.ThrowIfNull(filter);
        if (filter.ExcludeMutators.Any(p => Matches(p, descriptor.Id)))
        {
            return false;
        }

        bool selected = !descriptor.NeedsTestLibrary
            && (filter.Level is { } level ? MutationLevels.Of(descriptor) <= level : descriptor.Profile <= filter.Profile);
        return selected || filter.IncludeMutators.Any(p => Matches(p, descriptor.Id));
    }
}
