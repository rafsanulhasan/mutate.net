using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using MutateNet.Core;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace MutateNet.CSharp.Mutators;

/// <summary><c>checked(x)</c> → <c>x</c>: a test has to overflow for the mutant to die.</summary>
internal sealed class CheckedMutator : IMutator
{
    private static readonly MutatorDescriptor s_remove = new("checked.remove", "checked", "checked(x) → x");

    public IReadOnlyList<MutatorDescriptor> Descriptors { get; } = [s_remove];

    public IReadOnlyList<SyntaxKind> Kinds { get; } = [SyntaxKind.CheckedExpression];

    public bool RequiresTypeCheck => true;

    public void Mutate(SyntaxNode node, SemanticModel model, List<MutationCandidate> output, CancellationToken cancellationToken)
    {
        var expression = (CheckedExpressionSyntax)node;
        output.Add(new(node, ParenthesizedExpression(expression.Expression.WithoutTrivia()), s_remove.Id, s_remove.Description));
    }
}
