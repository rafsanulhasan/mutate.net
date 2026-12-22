using System.Globalization;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using MutateNet.Core;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace MutateNet.CSharp.Mutators.Strong;

/// <summary>
/// Replaces numeric literals: <c>0</c> → <c>1</c> and <c>n</c> → <c>0</c> (strong profile), <c>n</c> → <c>n + 1</c> and
/// <c>n</c> → <c>-n</c> (all profile). The replacement keeps the literal's type, suffix included.
/// </summary>
internal sealed class ConstantMutator : IMutator
{
    private static readonly MutatorDescriptor s_zeroToOne = new("constant.zero-to-one", "constant", "0 → 1") { Profile = MutatorProfile.Strong };
    private static readonly MutatorDescriptor s_toZero = new("constant.to-zero", "constant", "n → 0") { Profile = MutatorProfile.Strong };
    private static readonly MutatorDescriptor s_increment = new("constant.increment", "constant", "n → n + 1") { Profile = MutatorProfile.All };
    private static readonly MutatorDescriptor s_negate = new("constant.negate", "constant", "n → -n") { Profile = MutatorProfile.All };

    public IReadOnlyList<MutatorDescriptor> Descriptors { get; } = [s_zeroToOne, s_toZero, s_increment, s_negate];

    public IReadOnlyList<SyntaxKind> Kinds { get; } = [SyntaxKind.NumericLiteralExpression];

    public bool RequiresTypeCheck => true;

    public void Mutate(SyntaxNode node, SemanticModel model, List<MutationCandidate> output, CancellationToken cancellationToken)
    {
        var literal = (LiteralExpressionSyntax)node;
        object? value = literal.Token.Value;
        if (value is null || node.Parent is PrefixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.UnaryMinusExpression } && value is uint or ulong)
        {
            return; // -2147483648 and its kin are only constants with the minus in front
        }

        // byte b = 5 converts a constant, and so does mode == 0 on an enum: a switched value is no constant and would
        // not convert. Only identity and ordinary numeric widening stay valid.
        Conversion conversion = model.GetConversion(literal, cancellationToken);
        if (conversion.IsConstantExpression || !(conversion.IsIdentity || (conversion.IsImplicit && conversion.IsNumeric)))
        {
            return;
        }

        decimal number;
        try
        {
            number = Convert.ToDecimal(value, CultureInfo.InvariantCulture);
        }
        catch (OverflowException)
        {
            number = 1m; // a double too large for decimal: never zero
        }

        if (number == 0)
        {
            Add(literal, 1, s_zeroToOne, output);
            return;
        }

        Add(literal, 0, s_toZero, output);
        Add(literal, null, s_increment, output);
        if (value is not (uint or ulong) && node.Parent is not PrefixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.UnaryMinusExpression })
        {
            ExpressionSyntax negated = PrefixUnaryExpression(SyntaxKind.UnaryMinusExpression, literal.WithoutTrivia());
            output.Add(new(literal, negated, s_negate.Id, s_negate.Description));
        }
    }

    /// <summary>Adds <paramref name="literal"/> replaced by <paramref name="target"/> (null: its value plus one).</summary>
    private static void Add(LiteralExpressionSyntax literal, int? target, MutatorDescriptor descriptor, List<MutationCandidate> output)
    {
        if (MakeLiteral(literal.Token.Value!, target) is { } replacement)
        {
            output.Add(new(literal, replacement, descriptor.Id, descriptor.Description));
        }
    }

    /// <summary>A literal of the same type as <paramref name="value"/>, or null when the new value does not fit it.</summary>
    internal static LiteralExpressionSyntax? MakeLiteral(object value, int? target)
    {
        try
        {
            return value switch
            {
                int i => Make(target ?? checked(i + 1), "", Literal),
                uint u => Make(target is { } t ? (uint)t : checked(u + 1), "U", Literal),
                long l => Make(target ?? checked(l + 1), "L", Literal),
                ulong ul => Make(target is { } t ? (ulong)t : checked(ul + 1), "UL", Literal),
                float f => Make(target ?? f + 1, "F", Literal),
                double d => Make(target ?? d + 1, "D", Literal),
                decimal m => Make(target ?? m + 1, "M", Literal),
                _ => null,
            };
        }
        catch (OverflowException)
        {
            return null;
        }
    }

    private static LiteralExpressionSyntax? Make<T>(T number, string suffix, Func<string, T, SyntaxToken> literal)
        where T : IFormattable
    {
        string text = number.ToString(number is float or double ? "R" : null, CultureInfo.InvariantCulture);
        if (number is float.PositiveInfinity or double.PositiveInfinity || number is float { } f && float.IsNaN(f) || number is double { } d && double.IsNaN(d))
        {
            return null; // 1.7976931348623157E+308 + 1 is still finite, but stay safe
        }

        return LiteralExpression(SyntaxKind.NumericLiteralExpression, literal(text + suffix, number));
    }
}
