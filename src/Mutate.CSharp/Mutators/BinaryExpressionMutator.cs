using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using MutateNet.Core;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace MutateNet.CSharp.Mutators;

/// <summary>Arithmetic, relational, equality, logical, bitwise and null-coalescing binary operators.</summary>
internal sealed class BinaryExpressionMutator : IMutator
{
    private readonly record struct Rule(SyntaxKind To, SyntaxKind Token, MutatorDescriptor Descriptor);

    private static readonly Dictionary<SyntaxKind, Rule[]> s_rules = BuildRules(out s_descriptors);
    private static readonly MutatorDescriptor[] s_descriptors;

    private static readonly MutatorDescriptor s_coalesceLeft = new("null.coalesce-left", "null", "a ?? b → a");
    private static readonly MutatorDescriptor s_coalesceRight = new("null.coalesce-right", "null", "a ?? b → b");
    private static readonly MutatorDescriptor s_coalesceSwap = new("null.coalesce-swap", "null", "a ?? b → b ?? a");
    private static readonly MutatorDescriptor s_xorToNot = new("bit.xor-to-not", "bitwise", "a ^ b → ~(a ^ b)");

    public IReadOnlyList<MutatorDescriptor> Descriptors { get; } = [.. s_descriptors, s_coalesceLeft, s_coalesceRight, s_coalesceSwap, s_xorToNot];

    public IReadOnlyList<SyntaxKind> Kinds { get; } = [.. s_rules.Keys, SyntaxKind.CoalesceExpression];

    public bool RequiresTypeCheck => true;

    public void Mutate(SyntaxNode node, SemanticModel model, List<MutationCandidate> output, CancellationToken cancellationToken)
    {
        var binary = (BinaryExpressionSyntax)node;
        if (binary.IsKind(SyntaxKind.CoalesceExpression))
        {
            output.Add(new(binary, binary.Left.WithoutTrivia(), s_coalesceLeft.Id, s_coalesceLeft.Description));
            output.Add(new(binary, binary.Right.WithoutTrivia(), s_coalesceRight.Id, s_coalesceRight.Description));
            if (model.GetTypeInfo(binary.Right, cancellationToken).Type is { } right
                && (right.IsReferenceType || right.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T))
            {
                // Only a nullable value can stand on the left of ??.
                BinaryExpressionSyntax swapped = BinaryExpression(SyntaxKind.CoalesceExpression, binary.Right.WithoutTrivia(), binary.Left.WithoutTrivia());
                output.Add(new(binary, swapped, s_coalesceSwap.Id, s_coalesceSwap.Description));
            }

            return;
        }

        if (!s_rules.TryGetValue(binary.Kind(), out Rule[]? rules))
        {
            return;
        }

        foreach (Rule rule in rules)
        {
            BinaryExpressionSyntax replacement = BinaryExpression(
                rule.To,
                binary.Left,
                Token(rule.Token).WithTriviaFrom(binary.OperatorToken),
                binary.Right).WithoutTrivia();
            output.Add(new(binary, replacement, rule.Descriptor.Id, rule.Descriptor.Description));
        }

        if (binary.IsKind(SyntaxKind.ExclusiveOrExpression))
        {
            // ~ has no meaning on bools: the type check drops this one there.
            ExpressionSyntax inverted = PrefixUnaryExpression(SyntaxKind.BitwiseNotExpression, ParenthesizedExpression(binary.WithoutTrivia()));
            output.Add(new(binary, inverted, s_xorToNot.Id, s_xorToNot.Description));
        }
    }

    private static Dictionary<SyntaxKind, Rule[]> BuildRules(out MutatorDescriptor[] descriptors)
    {
        var all = new List<MutatorDescriptor>();
        var rules = new Dictionary<SyntaxKind, Rule[]>();

        void Add(SyntaxKind from, string fromText, params (SyntaxKind To, SyntaxKind Token, string Group, string Id, string ToText)[] targets)
        {
            var list = new Rule[targets.Length];
            for (int i = 0; i < targets.Length; i++)
            {
                var (to, token, group, id, toText) = targets[i];
                var descriptor = new MutatorDescriptor(id, group, $"{fromText} → {toText}");
                all.Add(descriptor);
                list[i] = new Rule(to, token, descriptor);
            }

            rules.Add(from, list);
        }

        const string Arith = "arithmetic", Rel = "relational", Eq = "equality", Logic = "logical", Bit = "bitwise";
        Add(SyntaxKind.AddExpression, "+", (SyntaxKind.SubtractExpression, SyntaxKind.MinusToken, Arith, "arith.plus-to-minus", "-"));
        Add(SyntaxKind.SubtractExpression, "-", (SyntaxKind.AddExpression, SyntaxKind.PlusToken, Arith, "arith.minus-to-plus", "+"));
        Add(SyntaxKind.MultiplyExpression, "*", (SyntaxKind.DivideExpression, SyntaxKind.SlashToken, Arith, "arith.mul-to-div", "/"));
        Add(SyntaxKind.DivideExpression, "/", (SyntaxKind.MultiplyExpression, SyntaxKind.AsteriskToken, Arith, "arith.div-to-mul", "*"));
        Add(SyntaxKind.ModuloExpression, "%", (SyntaxKind.MultiplyExpression, SyntaxKind.AsteriskToken, Arith, "arith.mod-to-mul", "*"));

        Add(SyntaxKind.LessThanExpression, "<",
            (SyntaxKind.LessThanOrEqualExpression, SyntaxKind.LessThanEqualsToken, Rel, "rel.lt-to-le", "<="),
            (SyntaxKind.GreaterThanOrEqualExpression, SyntaxKind.GreaterThanEqualsToken, Rel, "rel.lt-to-ge", ">="));
        Add(SyntaxKind.LessThanOrEqualExpression, "<=",
            (SyntaxKind.LessThanExpression, SyntaxKind.LessThanToken, Rel, "rel.le-to-lt", "<"),
            (SyntaxKind.GreaterThanExpression, SyntaxKind.GreaterThanToken, Rel, "rel.le-to-gt", ">"));
        Add(SyntaxKind.GreaterThanExpression, ">",
            (SyntaxKind.GreaterThanOrEqualExpression, SyntaxKind.GreaterThanEqualsToken, Rel, "rel.gt-to-ge", ">="),
            (SyntaxKind.LessThanOrEqualExpression, SyntaxKind.LessThanEqualsToken, Rel, "rel.gt-to-le", "<="));
        Add(SyntaxKind.GreaterThanOrEqualExpression, ">=",
            (SyntaxKind.GreaterThanExpression, SyntaxKind.GreaterThanToken, Rel, "rel.ge-to-gt", ">"),
            (SyntaxKind.LessThanExpression, SyntaxKind.LessThanToken, Rel, "rel.ge-to-lt", "<"));

        Add(SyntaxKind.EqualsExpression, "==", (SyntaxKind.NotEqualsExpression, SyntaxKind.ExclamationEqualsToken, Eq, "eq.eq-to-ne", "!="));
        Add(SyntaxKind.NotEqualsExpression, "!=", (SyntaxKind.EqualsExpression, SyntaxKind.EqualsEqualsToken, Eq, "eq.ne-to-eq", "=="));

        Add(SyntaxKind.LogicalAndExpression, "&&", (SyntaxKind.LogicalOrExpression, SyntaxKind.BarBarToken, Logic, "logic.and-to-or", "||"));
        Add(SyntaxKind.LogicalOrExpression, "||", (SyntaxKind.LogicalAndExpression, SyntaxKind.AmpersandAmpersandToken, Logic, "logic.or-to-and", "&&"));

        Add(SyntaxKind.BitwiseAndExpression, "&", (SyntaxKind.BitwiseOrExpression, SyntaxKind.BarToken, Bit, "bit.and-to-or", "|"));
        Add(SyntaxKind.BitwiseOrExpression, "|", (SyntaxKind.BitwiseAndExpression, SyntaxKind.AmpersandToken, Bit, "bit.or-to-and", "&"));
        // On bools ^ is "not equal": == is its logical opposite. The type check keeps it off integers.
        Add(SyntaxKind.ExclusiveOrExpression, "^",
            (SyntaxKind.BitwiseAndExpression, SyntaxKind.AmpersandToken, Bit, "bit.xor-to-and", "&"),
            (SyntaxKind.EqualsExpression, SyntaxKind.EqualsEqualsToken, Logic, "logic.xor-to-eq", "=="));
        Add(SyntaxKind.LeftShiftExpression, "<<",
            (SyntaxKind.RightShiftExpression, SyntaxKind.GreaterThanGreaterThanToken, Bit, "bit.shl-to-shr", ">>"),
            (SyntaxKind.UnsignedRightShiftExpression, SyntaxKind.GreaterThanGreaterThanGreaterThanToken, Bit, "bit.shl-to-ushr", ">>>"));
        Add(SyntaxKind.RightShiftExpression, ">>",
            (SyntaxKind.LeftShiftExpression, SyntaxKind.LessThanLessThanToken, Bit, "bit.shr-to-shl", "<<"),
            (SyntaxKind.UnsignedRightShiftExpression, SyntaxKind.GreaterThanGreaterThanGreaterThanToken, Bit, "bit.shr-to-ushr", ">>>"));
        Add(SyntaxKind.UnsignedRightShiftExpression, ">>>",
            (SyntaxKind.LeftShiftExpression, SyntaxKind.LessThanLessThanToken, Bit, "bit.ushr-to-shl", "<<"),
            (SyntaxKind.RightShiftExpression, SyntaxKind.GreaterThanGreaterThanToken, Bit, "bit.ushr-to-shr", ">>"));

        descriptors = [.. all];
        return rules;
    }
}
