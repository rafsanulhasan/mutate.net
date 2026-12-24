using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using MutateNet.Core;

namespace MutateNet.CSharp.Mutators;

/// <summary>
/// Proposes mutations for the syntax kinds it declares. Mutators only propose: placement rules and the
/// semantic type check are applied by the generator, so a mutator stays a small table-driven rewrite.
/// </summary>
internal interface IMutator
{
    /// <summary>Every mutator id this mutator can produce.</summary>
    IReadOnlyList<MutatorDescriptor> Descriptors { get; }

    /// <summary>The syntax kinds this mutator inspects; the generator calls it for no other node.</summary>
    IReadOnlyList<SyntaxKind> Kinds { get; }

    /// <summary>Adds candidate mutations of <paramref name="node"/> to <paramref name="output"/>.</summary>
    void Mutate(SyntaxNode node, SemanticModel model, List<MutationCandidate> output, CancellationToken cancellationToken);

    /// <summary>
    /// True when the replacement must have exactly the original's type (checked by speculative binding).
    /// Mutators whose replacements cannot change the type leave it off to skip that cost.
    /// </summary>
    bool RequiresTypeCheck => false;
}
