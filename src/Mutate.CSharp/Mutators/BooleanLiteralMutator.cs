using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using MutateNet.Core;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace MutateNet.CSharp.Mutators;

/// <summary><c>true</c> ↔ <c>false</c>, except the condition of an intentional infinite loop.</summary>
internal sealed class BooleanLiteralMutator : IMutator
{
    private static readonly MutatorDescriptor s_trueToFalse = new("bool.true-to-false", "boolean", "true → false");
    private static readonly MutatorDescriptor s_falseToTrue = new("bool.false-to-true", "boolean", "false → true");

    public IReadOnlyList<MutatorDescriptor> Descriptors { get; } = [s_trueToFalse, s_falseToTrue];

    public IReadOnlyList<SyntaxKind> Kinds { get; } = [SyntaxKind.TrueLiteralExpression, SyntaxKind.FalseLiteralExpression];

    public bool RequiresTypeCheck => false;

    public void Mutate(SyntaxNode node, SemanticModel model, List<MutationCandidate> output, CancellationToken cancellationToken)
    {
        if (node.Parent is WhileStatementSyntax or DoStatementSyntax or ForStatementSyntax)
        {
            // while (true) { ... } is a loop shape, not a condition; flipping it only produces compile errors
            // (unreachable code, missing returns) or trivially killed mutants.
            return;
        }

        if (node.IsKind(SyntaxKind.TrueLiteralExpression))
        {
            output.Add(new(node, LiteralExpression(SyntaxKind.FalseLiteralExpression), s_trueToFalse.Id, s_trueToFalse.Description));
        }
        else
        {
            output.Add(new(node, LiteralExpression(SyntaxKind.TrueLiteralExpression), s_falseToTrue.Id, s_falseToTrue.Description));
        }
    }
}
