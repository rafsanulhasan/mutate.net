using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using MutateNet.Core;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace MutateNet.CSharp.Mutators;

/// <summary>Compound assignment operators (<c>+=</c> ↔ <c>-=</c> and friends, <c>??=</c> → <c>=</c>).</summary>
internal sealed class AssignmentMutator : IMutator
{
    private readonly record struct Rule(SyntaxKind To, SyntaxKind Token, MutatorDescriptor Descriptor);

    private static readonly Dictionary<SyntaxKind, Rule> s_rules = new()
    {
        [SyntaxKind.AddAssignmentExpression] = new(SyntaxKind.SubtractAssignmentExpression, SyntaxKind.MinusEqualsToken, new("assign.add-to-sub", "assignment", "+= → -=")),
        [SyntaxKind.SubtractAssignmentExpression] = new(SyntaxKind.AddAssignmentExpression, SyntaxKind.PlusEqualsToken, new("assign.sub-to-add", "assignment", "-= → +=")),
        [SyntaxKind.MultiplyAssignmentExpression] = new(SyntaxKind.DivideAssignmentExpression, SyntaxKind.SlashEqualsToken, new("assign.mul-to-div", "assignment", "*= → /=")),
        [SyntaxKind.DivideAssignmentExpression] = new(SyntaxKind.MultiplyAssignmentExpression, SyntaxKind.AsteriskEqualsToken, new("assign.div-to-mul", "assignment", "/= → *=")),
        [SyntaxKind.ModuloAssignmentExpression] = new(SyntaxKind.MultiplyAssignmentExpression, SyntaxKind.AsteriskEqualsToken, new("assign.mod-to-mul", "assignment", "%= → *=")),
        [SyntaxKind.AndAssignmentExpression] = new(SyntaxKind.OrAssignmentExpression, SyntaxKind.BarEqualsToken, new("assign.and-to-or", "assignment", "&= → |=")),
        [SyntaxKind.OrAssignmentExpression] = new(SyntaxKind.AndAssignmentExpression, SyntaxKind.AmpersandEqualsToken, new("assign.or-to-and", "assignment", "|= → &=")),
        [SyntaxKind.ExclusiveOrAssignmentExpression] = new(SyntaxKind.AndAssignmentExpression, SyntaxKind.AmpersandEqualsToken, new("assign.xor-to-and", "assignment", "^= → &=")),
        [SyntaxKind.LeftShiftAssignmentExpression] = new(SyntaxKind.RightShiftAssignmentExpression, SyntaxKind.GreaterThanGreaterThanEqualsToken, new("assign.shl-to-shr", "assignment", "<<= → >>=")),
        [SyntaxKind.RightShiftAssignmentExpression] = new(SyntaxKind.LeftShiftAssignmentExpression, SyntaxKind.LessThanLessThanEqualsToken, new("assign.shr-to-shl", "assignment", ">>= → <<=")),
        [SyntaxKind.CoalesceAssignmentExpression] = new(SyntaxKind.SimpleAssignmentExpression, SyntaxKind.EqualsToken, new("assign.coalesce-to-plain", "assignment", "??= → =")),
    };

    public IReadOnlyList<MutatorDescriptor> Descriptors { get; } = [.. s_rules.Values.Select(r => r.Descriptor)];

    public IReadOnlyList<SyntaxKind> Kinds { get; } = [.. s_rules.Keys];

    public bool RequiresTypeCheck => true;

    public void Mutate(SyntaxNode node, SemanticModel model, List<MutationCandidate> output, CancellationToken cancellationToken)
    {
        var assignment = (AssignmentExpressionSyntax)node;
        if (!s_rules.TryGetValue(assignment.Kind(), out Rule rule))
        {
            return;
        }

        if (model.GetSymbolInfo(assignment.Left, cancellationToken).Symbol is IEventSymbol)
        {
            // Swapping += and -= on an event only turns a subscription into a no-op unsubscription.
            return;
        }

        AssignmentExpressionSyntax replacement = AssignmentExpression(
            rule.To,
            assignment.Left,
            Token(rule.Token).WithTriviaFrom(assignment.OperatorToken),
            assignment.Right).WithoutTrivia();
        output.Add(new(assignment, replacement, rule.Descriptor.Id, rule.Descriptor.Description));
    }
}
