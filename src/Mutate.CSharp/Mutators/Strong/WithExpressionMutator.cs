using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using MutateNet.Core;
using MutateNet.CSharp.Mutators.Store;

namespace MutateNet.CSharp.Mutators.Strong;

/// <summary>Drops a non-destructive mutation (strong profile): <c>x with { A = 1 }</c> → <c>x</c>.</summary>
internal sealed class WithExpressionMutator : IMutator
{
    private static readonly MutatorDescriptor s_remove = new("with.remove", "with", "x with { A = 1 } → x") { Profile = MutatorProfile.Strong };

    public IReadOnlyList<MutatorDescriptor> Descriptors { get; } = [s_remove];

    public IReadOnlyList<SyntaxKind> Kinds { get; } = [SyntaxKind.WithExpression];

    public void Mutate(SyntaxNode node, SemanticModel model, List<MutationCandidate> output, CancellationToken cancellationToken)
    {
        var with = (WithExpressionSyntax)node;
        if (with.Initializer.Expressions.Count > 0 && !ReducerMutator.Covers(with, model, cancellationToken))
        {
            output.Add(new(with, with.Expression.WithoutTrivia(), s_remove.Id, s_remove.Description));
        }
    }
}
