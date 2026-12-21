using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using MutateNet.Core;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace MutateNet.CSharp.Mutators;

/// <summary>Increment ↔ decrement, <c>+x</c> → <c>-x</c>, and removal of <c>!</c>, unary <c>-</c> and <c>~</c>.</summary>
internal sealed class UnaryMutator : IMutator
{
    private static readonly MutatorDescriptor s_preIncToDec = new("unary.preinc-to-predec", "unary", "++x → --x");
    private static readonly MutatorDescriptor s_preDecToInc = new("unary.predec-to-preinc", "unary", "--x → ++x");
    private static readonly MutatorDescriptor s_postIncToDec = new("unary.postinc-to-postdec", "unary", "x++ → x--");
    private static readonly MutatorDescriptor s_postDecToInc = new("unary.postdec-to-postinc", "unary", "x-- → x++");
    private static readonly MutatorDescriptor s_removeNegate = new("unary.remove-negate", "unary", "-x → x");
    private static readonly MutatorDescriptor s_plusToMinus = new("unary.plus-to-minus", "unary", "+x → -x");
    private static readonly MutatorDescriptor s_removeBitwiseNot = new("unary.remove-bitwise-not", "unary", "~x → x");
    private static readonly MutatorDescriptor s_removeNot = new("logic.remove-not", "logical", "!x → x");

    public IReadOnlyList<MutatorDescriptor> Descriptors { get; } =
        [s_preIncToDec, s_preDecToInc, s_postIncToDec, s_postDecToInc, s_removeNegate, s_plusToMinus, s_removeBitwiseNot, s_removeNot];

    public IReadOnlyList<SyntaxKind> Kinds { get; } =
    [
        SyntaxKind.PreIncrementExpression, SyntaxKind.PreDecrementExpression,
        SyntaxKind.PostIncrementExpression, SyntaxKind.PostDecrementExpression,
        SyntaxKind.UnaryMinusExpression, SyntaxKind.UnaryPlusExpression, SyntaxKind.BitwiseNotExpression, SyntaxKind.LogicalNotExpression,
    ];

    public bool RequiresTypeCheck => true;

    public void Mutate(SyntaxNode node, SemanticModel model, List<MutationCandidate> output, CancellationToken cancellationToken)
    {
        switch (node)
        {
            case PrefixUnaryExpressionSyntax prefix when prefix.IsKind(SyntaxKind.PreIncrementExpression):
                output.Add(new(node, PrefixUnaryExpression(SyntaxKind.PreDecrementExpression, prefix.Operand), s_preIncToDec.Id, s_preIncToDec.Description));
                break;
            case PrefixUnaryExpressionSyntax prefix when prefix.IsKind(SyntaxKind.PreDecrementExpression):
                output.Add(new(node, PrefixUnaryExpression(SyntaxKind.PreIncrementExpression, prefix.Operand), s_preDecToInc.Id, s_preDecToInc.Description));
                break;
            case PostfixUnaryExpressionSyntax postfix when postfix.IsKind(SyntaxKind.PostIncrementExpression):
                output.Add(new(node, PostfixUnaryExpression(SyntaxKind.PostDecrementExpression, postfix.Operand), s_postIncToDec.Id, s_postIncToDec.Description));
                break;
            case PostfixUnaryExpressionSyntax postfix when postfix.IsKind(SyntaxKind.PostDecrementExpression):
                output.Add(new(node, PostfixUnaryExpression(SyntaxKind.PostIncrementExpression, postfix.Operand), s_postDecToInc.Id, s_postDecToInc.Description));
                break;
            case PrefixUnaryExpressionSyntax prefix when prefix.IsKind(SyntaxKind.UnaryMinusExpression):
                // -1 → 1 flips the sign of a constant, as Stryker.NET's -1 → +1 does.
                output.Add(new(node, prefix.Operand.WithoutTrivia(), s_removeNegate.Id, s_removeNegate.Description));
                break;
            case PrefixUnaryExpressionSyntax prefix when prefix.IsKind(SyntaxKind.UnaryPlusExpression):
                output.Add(new(node, PrefixUnaryExpression(SyntaxKind.UnaryMinusExpression, prefix.Operand.WithoutTrivia()), s_plusToMinus.Id, s_plusToMinus.Description));
                break;
            case PrefixUnaryExpressionSyntax prefix when prefix.IsKind(SyntaxKind.BitwiseNotExpression):
                output.Add(new(node, prefix.Operand.WithoutTrivia(), s_removeBitwiseNot.Id, s_removeBitwiseNot.Description));
                break;
            case PrefixUnaryExpressionSyntax prefix when prefix.IsKind(SyntaxKind.LogicalNotExpression):
                output.Add(new(node, prefix.Operand.WithoutTrivia(), s_removeNot.Id, s_removeNot.Description));
                break;
        }
    }
}
