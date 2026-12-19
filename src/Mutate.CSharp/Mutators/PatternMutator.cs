using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using MutateNet.Core;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace MutateNet.CSharp.Mutators;

/// <summary>
/// <c>x is P</c> ↔ <c>x is not P</c>, and <c>or</c> ↔ <c>and</c> between patterns. The whole <c>is</c> expression is
/// switched, since a pattern itself has to be constant.
/// </summary>
internal sealed class PatternMutator : IMutator
{
    private static readonly MutatorDescriptor s_negate = new("pattern.negate", "pattern", "x is P → x is not P");
    private static readonly MutatorDescriptor s_removeNot = new("pattern.remove-not", "pattern", "x is not P → x is P");
    private static readonly MutatorDescriptor s_orToAnd = new("pattern.or-to-and", "pattern", "P or Q → P and Q");
    private static readonly MutatorDescriptor s_andToOr = new("pattern.and-to-or", "pattern", "P and Q → P or Q");

    public IReadOnlyList<MutatorDescriptor> Descriptors { get; } = [s_negate, s_removeNot, s_orToAnd, s_andToOr];

    public IReadOnlyList<SyntaxKind> Kinds { get; } = [SyntaxKind.IsPatternExpression];

    public bool RequiresTypeCheck => false;

    public void Mutate(SyntaxNode node, SemanticModel model, List<MutationCandidate> output, CancellationToken cancellationToken)
    {
        var isPattern = (IsPatternExpressionSyntax)node;
        PatternSyntax pattern = isPattern.Pattern;
        if (pattern is UnaryPatternSyntax { OperatorToken.RawKind: (int)SyntaxKind.NotKeyword } not)
        {
            PatternSyntax inner = not.Pattern is ParenthesizedPatternSyntax parenthesized ? parenthesized.Pattern : not.Pattern;
            output.Add(new(node, isPattern.WithPattern(inner.WithoutTrivia()).WithoutTrivia(), s_removeNot.Id, s_removeNot.Description));
        }
        else if (pattern is not VarPatternSyntax and not DiscardPatternSyntax)
        {
            PatternSyntax negated = UnaryPattern(Token(SyntaxKind.NotKeyword).WithTrailingTrivia(Space), pattern is BinaryPatternSyntax ? ParenthesizedPattern(pattern.WithoutTrivia()) : pattern.WithoutTrivia());
            output.Add(new(node, isPattern.WithPattern(negated).WithoutTrivia(), s_negate.Id, s_negate.Description));
        }

        foreach (BinaryPatternSyntax binary in pattern.DescendantNodesAndSelf().OfType<BinaryPatternSyntax>())
        {
            bool isOr = binary.IsKind(SyntaxKind.OrPattern);
            if (isOr && (IsDisjoint(binary.Left) || IsDisjoint(binary.Right)))
            {
                continue; // "A or B" of constants or types would become "A and B", which never matches and does not compile
            }

            MutatorDescriptor descriptor = isOr ? s_orToAnd : s_andToOr;
            BinaryPatternSyntax swapped = BinaryPattern(
                isOr ? SyntaxKind.AndPattern : SyntaxKind.OrPattern,
                binary.Left,
                Token(isOr ? SyntaxKind.AndKeyword : SyntaxKind.OrKeyword).WithTriviaFrom(binary.OperatorToken),
                binary.Right);
            output.Add(new(node, isPattern.ReplaceNode(binary, swapped).WithoutTrivia(), descriptor.Id, descriptor.Description));
        }
    }

    /// <summary>True when the pattern is (an or of) constants or types, which cannot all match one value.</summary>
    private static bool IsDisjoint(PatternSyntax pattern) => pattern switch
    {
        ParenthesizedPatternSyntax p => IsDisjoint(p.Pattern),
        BinaryPatternSyntax { RawKind: (int)SyntaxKind.OrPattern } b => IsDisjoint(b.Left) || IsDisjoint(b.Right),
        ConstantPatternSyntax or TypePatternSyntax or DeclarationPatternSyntax => true,
        RecursivePatternSyntax { Type: not null } => true,
        _ => false,
    };
}
