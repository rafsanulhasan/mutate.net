using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace MutateNet.Testing;

/// <summary>
/// Tells mutate.net to leave out the mutants of a type, a member or the whole project: all of them, or those of the mutators named. They stay in
/// the reports as ignored, outside the mutation score.
/// </summary>
/// <example>
/// <code>
/// [ExcludeFromMutationCoverage("arith.*", Reason = "The bank's rounding is checked by hand.")]
/// public decimal Round(decimal amount) => ...
///
/// [assembly: ExcludeFromMutationCoverage("string.*", Scope = "type", Target = "~T:Bank.Domain.Money")]
/// </code>
/// </example>
/// <remarks>
/// The compiler leaves the attribute out of the assembly, so what ships does not need this package. mutate.net knows it by its name, in any
/// namespace: a class of your own with the name, this constructor and these properties works too.
/// </remarks>
[Conditional("MUTATE_NET_KEEP_ATTRIBUTES")]
[AttributeUsage(
    AttributeTargets.Assembly | AttributeTargets.Class | AttributeTargets.Struct | AttributeTargets.Interface | AttributeTargets.Constructor
    | AttributeTargets.Method | AttributeTargets.Property | AttributeTargets.Event,
    AllowMultiple = true,
    Inherited = false)]
public sealed class ExcludeFromMutationCoverageAttribute : Attribute
{
    /// <summary>Leaves out the mutants of the mutators named.</summary>
    /// <param name="mutators">Mutators (<c>arith.plus-to-minus</c>) or groups (<c>arith.*</c>); none for every mutator.</param>
    public ExcludeFromMutationCoverageAttribute(params string[] mutators) =>
        Mutators = new HashSet<string>(mutators ?? throw new ArgumentNullException(nameof(mutators)), StringComparer.Ordinal);

    /// <summary>The mutators and groups that are left out; empty for every mutator.</summary>
    public HashSet<string> Mutators { get; }

    /// <summary>Why, for the reports.</summary>
    public string? Reason { get; set; }

    /// <summary>On the assembly: what <see cref="Target"/> names, <c>namespace</c>, <c>namespaceanddescendants</c>, <c>type</c> or <c>member</c>.</summary>
    public string? Scope { get; set; }

    /// <summary>
    /// On the assembly: the documentation id of what is left out, as in .NET's <c>SuppressMessage</c>: <c>~N:Bank.Domain</c>,
    /// <c>~T:Bank.Domain.Money</c>, <c>~M:Bank.Domain.Money.Round(System.Decimal)</c>.
    /// </summary>
    public string? Target { get; set; }
}
