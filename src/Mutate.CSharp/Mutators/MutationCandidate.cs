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
}
