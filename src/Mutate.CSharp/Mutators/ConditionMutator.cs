using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using MutateNet.Core;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace MutateNet.CSharp.Mutators;

/// <summary>
/// The condition of an <c>if</c>, a loop or a <c>?:</c> becomes <c>true</c>, <c>false</c> or its negation, so a test
/// has to exercise both outcomes.
/// </summary>
internal sealed class ConditionMutator : IMutator
{
    private static readonly MutatorDescriptor s_toTrue = new("conditional.to-true", "conditional", "condition → true");
    private static readonly MutatorDescriptor s_toFalse = new("conditional.to-false", "conditional", "condition → false");
    private static readonly MutatorDescriptor s_negate = new("conditional.negate", "conditional", "condition → !(condition)");

    public IReadOnlyList<MutatorDescriptor> Descriptors { get; } = [s_toTrue, s_toFalse, s_negate];

    public IReadOnlyList<SyntaxKind> Kinds { get; } =
    [
        SyntaxKind.IfStatement, SyntaxKind.WhileStatement, SyntaxKind.DoStatement, SyntaxKind.ForStatement,
        SyntaxKind.ConditionalExpression,
    ];

    public bool RequiresTypeCheck => false;

    public void Mutate(SyntaxNode node, SemanticModel model, List<MutationCandidate> output, CancellationToken cancellationToken)
    {
        ExpressionSyntax? condition = node switch
        {
            IfStatementSyntax s => s.Condition,
            WhileStatementSyntax s => s.Condition,
            DoStatementSyntax s => s.Condition,
            ForStatementSyntax s => s.Condition,
            ConditionalExpressionSyntax e => e.Condition,
            _ => null,
        };

        if (condition is null || condition is LiteralExpressionSyntax
            || model.GetTypeInfo(condition, cancellationToken).Type?.SpecialType != SpecialType.System_Boolean)
        {
            return; // no condition, a constant, or a type with its own true/false operators
        }

        output.Add(new(condition, LiteralExpression(SyntaxKind.TrueLiteralExpression), s_toTrue.Id, s_toTrue.Description));
        output.Add(new(condition, LiteralExpression(SyntaxKind.FalseLiteralExpression), s_toFalse.Id, s_toFalse.Description));
        if (!condition.IsKind(SyntaxKind.LogicalNotExpression))
        {
            // !x already gets "x" from logic.remove-not.
            output.Add(new(condition, PrefixUnaryExpression(SyntaxKind.LogicalNotExpression, ParenthesizedExpression(condition.WithoutTrivia())), s_negate.Id, s_negate.Description));
        }
    }
}
