using Microsoft.CodeAnalysis;

namespace MutateNet.CSharp.Mutators;

/// <summary>
/// One proposed change: replace <see cref="Original"/> with <see cref="Replacement"/>. Both are expressions
/// or both are statements. The replacement is built from the original's (unmutated) children.
/// </summary>
internal readonly record struct MutationCandidate(SyntaxNode Original, SyntaxNode Replacement, string MutatorId, string Description)
{
    /// <summary>The replacement as reports show it, for one whose code means nothing to a reader; null shows the code.</summary>
    public string? Shown { get; init; }

    /// <summary>
    /// The change itself, when it is a small part of <see cref="Original"/> that cannot be switched on its own: reports show it, at its own
    /// place. Null shows the whole.
    /// </summary>
    public (SyntaxNode Original, SyntaxNode Replacement)? Part { get; init; }

    /// <summary>Statements besides <see cref="Original"/> that do not run either while the mutant is active; null for none.</summary>
    public IReadOnlyList<SyntaxNode>? AlsoRemoved { get; init; }
}
