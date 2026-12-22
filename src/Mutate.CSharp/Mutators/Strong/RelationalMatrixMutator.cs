using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using MutateNet.Core;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace MutateNet.CSharp.Mutators.Strong;

/// <summary>
/// The rest of the relational operator matrix (strong profile): each of <c>&lt; &lt;= &gt; &gt;= == !=</c> becomes every
/// other one that the default mutators (boundary and negation swaps) do not already produce. The type check drops
/// operators the operands do not support (<c>&lt;</c> on strings or bools).
/// </summary>
internal sealed class RelationalMatrixMutator : IMutator
{
    private static readonly (SyntaxKind Kind, SyntaxKind Token, string Name, string Text, string Group)[] s_operators =
    [
        (SyntaxKind.LessThanExpression, SyntaxKind.LessThanToken, "lt", "<", "rel"),
        (SyntaxKind.LessThanOrEqualExpression, SyntaxKind.LessThanEqualsToken, "le", "<=", "rel"),
        (SyntaxKind.GreaterThanExpression, SyntaxKind.GreaterThanToken, "gt", ">", "rel"),
        (SyntaxKind.GreaterThanOrEqualExpression, SyntaxKind.GreaterThanEqualsToken, "ge", ">=", "rel"),
        (SyntaxKind.EqualsExpression, SyntaxKind.EqualsEqualsToken, "eq", "==", "eq"),
        (SyntaxKind.NotEqualsExpression, SyntaxKind.ExclamationEqualsToken, "ne", "!=", "eq"),
    ];

    // What the default BinaryExpressionMutator already does: those pairs stay its own.
    private static readonly HashSet<(string From, string To)> s_default =
    [
        ("lt", "le"), ("lt", "ge"), ("le", "lt"), ("le", "gt"), ("gt", "ge"), ("gt", "le"), ("ge", "gt"), ("ge", "lt"),
        ("eq", "ne"), ("ne", "eq"),
    ];

    private readonly Dictionary<SyntaxKind, (SyntaxKind Kind, SyntaxKind Token, MutatorDescriptor Descriptor)[]> _rules = [];

    public RelationalMatrixMutator()
    {
        var descriptors = new List<MutatorDescriptor>();
        foreach (var from in s_operators)
        {
            var rules = new List<(SyntaxKind, SyntaxKind, MutatorDescriptor)>();
            foreach (var to in s_operators)
            {
                if (from.Kind == to.Kind || s_default.Contains((from.Name, to.Name)))
                {
                    continue;
                }

                var descriptor = new MutatorDescriptor($"{from.Group}.{from.Name}-to-{to.Name}", from.Group == "rel" ? "relational" : "equality", $"{from.Text} → {to.Text}")
                {
                    Profile = MutatorProfile.Strong,
                };
                descriptors.Add(descriptor);
                rules.Add((to.Kind, to.Token, descriptor));
            }

            _rules[from.Kind] = [.. rules];
        }

        Descriptors = descriptors;
        Kinds = [.. _rules.Keys];
    }

    public IReadOnlyList<MutatorDescriptor> Descriptors { get; }

    public IReadOnlyList<SyntaxKind> Kinds { get; }

    public bool RequiresTypeCheck => true;

    public void Mutate(SyntaxNode node, SemanticModel model, List<MutationCandidate> output, CancellationToken cancellationToken)
    {
        var binary = (BinaryExpressionSyntax)node;

        // x == null has no ordering, and x < null is always false: not a useful mutant.
        if (IsNullLike(binary.Left) || IsNullLike(binary.Right))
        {
            return;
        }

        foreach (var (kind, token, descriptor) in _rules[binary.Kind()])
        {
            BinaryExpressionSyntax replacement = BinaryExpression(kind, binary.Left, Token(token).WithTriviaFrom(binary.OperatorToken), binary.Right).WithoutTrivia();
            output.Add(new(binary, replacement, descriptor.Id, descriptor.Description));
        }
    }

    private static bool IsNullLike(ExpressionSyntax expression) =>
        expression.IsKind(SyntaxKind.NullLiteralExpression) || expression.IsKind(SyntaxKind.DefaultLiteralExpression);
}
