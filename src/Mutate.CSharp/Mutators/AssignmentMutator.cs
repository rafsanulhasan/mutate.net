using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using MutateNet.Core;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace MutateNet.CSharp.Mutators;

/// <summary>Compound assignment operators (<c>+=</c> ↔ <c>-=</c>, each bitwise and shift operator to the other two, <c>??=</c> → <c>=</c>).</summary>
internal sealed class AssignmentMutator : IMutator
{
    private readonly record struct Rule(SyntaxKind To, SyntaxKind Token, MutatorDescriptor Descriptor);

    private static readonly Dictionary<SyntaxKind, Rule[]> s_rules = new()
    {
        [SyntaxKind.AddAssignmentExpression] = [new(SyntaxKind.SubtractAssignmentExpression, SyntaxKind.MinusEqualsToken, new("assign.add-to-sub", "assignment", "+= → -="))],
        [SyntaxKind.SubtractAssignmentExpression] = [new(SyntaxKind.AddAssignmentExpression, SyntaxKind.PlusEqualsToken, new("assign.sub-to-add", "assignment", "-= → +="))],
        [SyntaxKind.MultiplyAssignmentExpression] = [new(SyntaxKind.DivideAssignmentExpression, SyntaxKind.SlashEqualsToken, new("assign.mul-to-div", "assignment", "*= → /="))],
        [SyntaxKind.DivideAssignmentExpression] = [new(SyntaxKind.MultiplyAssignmentExpression, SyntaxKind.AsteriskEqualsToken, new("assign.div-to-mul", "assignment", "/= → *="))],
        [SyntaxKind.ModuloAssignmentExpression] = [new(SyntaxKind.MultiplyAssignmentExpression, SyntaxKind.AsteriskEqualsToken, new("assign.mod-to-mul", "assignment", "%= → *="))],
        [SyntaxKind.AndAssignmentExpression] =
        [
            new(SyntaxKind.OrAssignmentExpression, SyntaxKind.BarEqualsToken, new("assign.and-to-or", "assignment", "&= → |=")),
            new(SyntaxKind.ExclusiveOrAssignmentExpression, SyntaxKind.CaretEqualsToken, new("assign.and-to-xor", "assignment", "&= → ^=")),
        ],
        [SyntaxKind.OrAssignmentExpression] =
        [
            new(SyntaxKind.AndAssignmentExpression, SyntaxKind.AmpersandEqualsToken, new("assign.or-to-and", "assignment", "|= → &=")),
            new(SyntaxKind.ExclusiveOrAssignmentExpression, SyntaxKind.CaretEqualsToken, new("assign.or-to-xor", "assignment", "|= → ^=")),
        ],
        [SyntaxKind.ExclusiveOrAssignmentExpression] =
        [
            new(SyntaxKind.AndAssignmentExpression, SyntaxKind.AmpersandEqualsToken, new("assign.xor-to-and", "assignment", "^= → &=")),
            new(SyntaxKind.OrAssignmentExpression, SyntaxKind.BarEqualsToken, new("assign.xor-to-or", "assignment", "^= → |=")),
        ],
        [SyntaxKind.LeftShiftAssignmentExpression] =
        [
            new(SyntaxKind.RightShiftAssignmentExpression, SyntaxKind.GreaterThanGreaterThanEqualsToken, new("assign.shl-to-shr", "assignment", "<<= → >>=")),
            new(SyntaxKind.UnsignedRightShiftAssignmentExpression, SyntaxKind.GreaterThanGreaterThanGreaterThanEqualsToken, new("assign.shl-to-ushr", "assignment", "<<= → >>>=")),
        ],
        [SyntaxKind.RightShiftAssignmentExpression] =
        [
            new(SyntaxKind.LeftShiftAssignmentExpression, SyntaxKind.LessThanLessThanEqualsToken, new("assign.shr-to-shl", "assignment", ">>= → <<=")),
            new(SyntaxKind.UnsignedRightShiftAssignmentExpression, SyntaxKind.GreaterThanGreaterThanGreaterThanEqualsToken, new("assign.shr-to-ushr", "assignment", ">>= → >>>=")),
        ],
        [SyntaxKind.UnsignedRightShiftAssignmentExpression] =
        [
            new(SyntaxKind.LeftShiftAssignmentExpression, SyntaxKind.LessThanLessThanEqualsToken, new("assign.ushr-to-shl", "assignment", ">>>= → <<=")),
            new(SyntaxKind.RightShiftAssignmentExpression, SyntaxKind.GreaterThanGreaterThanEqualsToken, new("assign.ushr-to-shr", "assignment", ">>>= → >>=")),
        ],
        [SyntaxKind.CoalesceAssignmentExpression] = [new(SyntaxKind.SimpleAssignmentExpression, SyntaxKind.EqualsToken, new("assign.coalesce-to-plain", "assignment", "??= → ="))],
    };

    public IReadOnlyList<MutatorDescriptor> Descriptors { get; } = [.. s_rules.Values.SelectMany(r => r).Select(r => r.Descriptor)];

    public IReadOnlyList<SyntaxKind> Kinds { get; } = [.. s_rules.Keys];

    public bool RequiresTypeCheck => true;

    public void Mutate(SyntaxNode node, SemanticModel model, List<MutationCandidate> output, CancellationToken cancellationToken)
    {
        var assignment = (AssignmentExpressionSyntax)node;
        if (!s_rules.TryGetValue(assignment.Kind(), out Rule[]? rules))
        {
            return;
        }

        if (model.GetSymbolInfo(assignment.Left, cancellationToken).Symbol is IEventSymbol)
        {
            // Swapping += and -= on an event only turns a subscription into a no-op unsubscription.
            return;
        }

        foreach (Rule rule in rules)
        {
            AssignmentExpressionSyntax replacement = AssignmentExpression(
                rule.To,
                assignment.Left,
                Token(rule.Token).WithTriviaFrom(assignment.OperatorToken),
                assignment.Right).WithoutTrivia();
            output.Add(new(assignment, replacement, rule.Descriptor.Id, rule.Descriptor.Description));
        }
    }
}
