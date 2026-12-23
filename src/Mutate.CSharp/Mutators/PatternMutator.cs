using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using MutateNet.Core;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace MutateNet.CSharp.Mutators;

/// <summary>
/// <c>x is P</c> ↔ <c>x is not P</c>, <c>or</c> ↔ <c>and</c> between patterns, and the relational patterns
/// (<c>&lt; 5</c>, <c>&gt;= 0</c>, ...) of <c>is</c> expressions, switch expressions and switch statements. A pattern
/// has to be constant, so the whole <c>is</c> expression, switch expression or switch statement is switched.
/// </summary>
internal sealed class PatternMutator : IMutator
{
    private static readonly MutatorDescriptor s_negate = new("pattern.negate", "pattern", "x is P → x is not P");
    private static readonly MutatorDescriptor s_removeNot = new("pattern.remove-not", "pattern", "x is not P → x is P");
    private static readonly MutatorDescriptor s_orToAnd = new("pattern.or-to-and", "pattern", "P or Q → P and Q");
    private static readonly MutatorDescriptor s_andToOr = new("pattern.and-to-or", "pattern", "P and Q → P or Q");

    private readonly record struct RelationalRule(SyntaxKind Token, MutatorDescriptor Descriptor);

    // The same boundary and opposite changes as the relational operators get.
    private static readonly Dictionary<SyntaxKind, RelationalRule[]> s_relational = new()
    {
        [SyntaxKind.LessThanToken] =
        [
            new(SyntaxKind.LessThanEqualsToken, new("pattern.lt-to-le", "pattern", "is < x → is <= x")),
            new(SyntaxKind.GreaterThanEqualsToken, new("pattern.lt-to-ge", "pattern", "is < x → is >= x")),
        ],
        [SyntaxKind.LessThanEqualsToken] =
        [
            new(SyntaxKind.LessThanToken, new("pattern.le-to-lt", "pattern", "is <= x → is < x")),
            new(SyntaxKind.GreaterThanToken, new("pattern.le-to-gt", "pattern", "is <= x → is > x")),
        ],
        [SyntaxKind.GreaterThanToken] =
        [
            new(SyntaxKind.GreaterThanEqualsToken, new("pattern.gt-to-ge", "pattern", "is > x → is >= x")),
            new(SyntaxKind.LessThanEqualsToken, new("pattern.gt-to-le", "pattern", "is > x → is <= x")),
        ],
        [SyntaxKind.GreaterThanEqualsToken] =
        [
            new(SyntaxKind.GreaterThanToken, new("pattern.ge-to-gt", "pattern", "is >= x → is > x")),
            new(SyntaxKind.LessThanToken, new("pattern.ge-to-lt", "pattern", "is >= x → is < x")),
        ],
    };

    public IReadOnlyList<MutatorDescriptor> Descriptors { get; } =
        [s_negate, s_removeNot, s_orToAnd, s_andToOr, .. s_relational.Values.SelectMany(r => r).Select(r => r.Descriptor)];

    public IReadOnlyList<SyntaxKind> Kinds { get; } = [SyntaxKind.IsPatternExpression, SyntaxKind.SwitchExpression, SyntaxKind.SwitchStatement];

    public bool RequiresTypeCheck => false;

    public void Mutate(SyntaxNode node, SemanticModel model, List<MutationCandidate> output, CancellationToken cancellationToken)
    {
        switch (node)
        {
            case IsPatternExpressionSyntax isPattern:
                MutateIsPattern(isPattern, model, output);
                break;
            case SwitchExpressionSyntax switchExpression:
                foreach (SwitchExpressionArmSyntax arm in switchExpression.Arms)
                {
                    MutateInside(switchExpression, arm.Pattern, model, output);
                }

                break;
            case SwitchStatementSyntax switchStatement:
                foreach (CasePatternSwitchLabelSyntax label in switchStatement.Sections.SelectMany(s => s.Labels).OfType<CasePatternSwitchLabelSyntax>())
                {
                    MutateInside(switchStatement, label.Pattern, model, output);
                }

                break;
        }
    }

    private static void MutateIsPattern(IsPatternExpressionSyntax isPattern, SemanticModel model, List<MutationCandidate> output)
    {
        PatternSyntax pattern = isPattern.Pattern;
        if (pattern is UnaryPatternSyntax { OperatorToken.RawKind: (int)SyntaxKind.NotKeyword } not)
        {
            PatternSyntax inner = not.Pattern is ParenthesizedPatternSyntax parenthesized ? parenthesized.Pattern : not.Pattern;
            output.Add(new(isPattern, isPattern.WithPattern(inner.WithoutTrivia()).WithoutTrivia(), s_removeNot.Id, s_removeNot.Description));
        }
        else if (pattern is not VarPatternSyntax and not DiscardPatternSyntax)
        {
            if (isPattern.SyntaxTree.Options is CSharpParseOptions { LanguageVersion: < LanguageVersion.CSharp9 })
            {
                // No "not" pattern before C# 9.
                output.Add(new(isPattern, PrefixUnaryExpression(SyntaxKind.LogicalNotExpression, ParenthesizedExpression(isPattern.WithoutTrivia())), s_negate.Id, s_negate.Description));
                return;
            }

            PatternSyntax negated = UnaryPattern(Token(SyntaxKind.NotKeyword).WithTrailingTrivia(Space), pattern is BinaryPatternSyntax ? ParenthesizedPattern(pattern.WithoutTrivia()) : pattern.WithoutTrivia());
            output.Add(new(isPattern, isPattern.WithPattern(negated).WithoutTrivia(), s_negate.Id, s_negate.Description));
        }

        MutateInside(isPattern, pattern, model, output);
    }

    /// <summary>Swaps <c>or</c>/<c>and</c> and the relational operators inside one pattern of <paramref name="site"/>.</summary>
    private static void MutateInside(SyntaxNode site, PatternSyntax pattern, SemanticModel model, List<MutationCandidate> output)
    {
        foreach (PatternSyntax inner in pattern.DescendantNodesAndSelf().OfType<PatternSyntax>())
        {
            switch (inner)
            {
                case BinaryPatternSyntax binary:
                    bool isOr = binary.IsKind(SyntaxKind.OrPattern);
                    if (isOr && !CanBecomeAnd(binary, pattern, model))
                    {
                        continue;
                    }

                    MutatorDescriptor descriptor = isOr ? s_orToAnd : s_andToOr;
                    BinaryPatternSyntax swapped = BinaryPattern(
                        isOr ? SyntaxKind.AndPattern : SyntaxKind.OrPattern,
                        binary.Left,
                        Token(isOr ? SyntaxKind.AndKeyword : SyntaxKind.OrKeyword).WithTriviaFrom(binary.OperatorToken),
                        binary.Right);
                    output.Add(new(site, site.ReplaceNode(binary, swapped).WithoutTrivia(), descriptor.Id, descriptor.Description));
                    break;

                case RelationalPatternSyntax relational when s_relational.TryGetValue(relational.OperatorToken.Kind(), out RelationalRule[]? rules):
                    foreach (RelationalRule rule in rules)
                    {
                        RelationalPatternSyntax changed = relational.WithOperatorToken(Token(rule.Token).WithTriviaFrom(relational.OperatorToken));
                        output.Add(new(site, site.ReplaceNode(relational, changed).WithoutTrivia(), rule.Descriptor.Id, rule.Descriptor.Description));
                    }

                    break;
            }
        }
    }

    /// <summary>
    /// "A or B" → "A and B" is a compile error when the whole pattern can then never match (two constants) or when
    /// the two sides test unrelated types. Inside a larger pattern, two constants only make that part never match.
    /// </summary>
    private static bool CanBecomeAnd(BinaryPatternSyntax binary, PatternSyntax root, SemanticModel model)
    {
        if (HasType(binary.Left, model) || HasType(binary.Right, model))
        {
            return false;
        }

        PatternSyntax top = root;
        while (top is ParenthesizedPatternSyntax parenthesized)
        {
            top = parenthesized.Pattern;
        }

        return top != binary || !(IsDisjoint(binary.Left) || IsDisjoint(binary.Right));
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

    /// <summary>True when the pattern tests a type; "or IOException" parses as a constant but names a type.</summary>
    private static bool HasType(PatternSyntax pattern, SemanticModel model) =>
        pattern.DescendantNodesAndSelf().Any(n => n is TypePatternSyntax or DeclarationPatternSyntax or RecursivePatternSyntax { Type: not null }
            || (n is ConstantPatternSyntax constant && model.GetSymbolInfo(constant.Expression).Symbol is ITypeSymbol));
}
