using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using MutateNet.Core;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace MutateNet.CSharp.Mutators.Property;

/// <summary>
/// For equality tests: breaks the contract of <c>Equals</c> and <c>GetHashCode</c>. Equal values get different hash
/// codes, <c>Equals</c> compares references, or it stops looking at one of the members it compares.
/// </summary>
internal sealed class EqualityMutator : IMutator
{
    private static readonly MutatorDescriptor s_hash = PropertyMutator.Descriptor("equality.identity-hash", "GetHashCode returns the object's identity hash: equal values get different hash codes");
    private static readonly MutatorDescriptor s_reference = PropertyMutator.Descriptor("equality.reference-equals", "Equals compares references instead of values");
    private static readonly MutatorDescriptor s_member = PropertyMutator.Descriptor("equality.ignore-member", "Equals ignores one of the members it compares: a && b → a && true");

    public IReadOnlyList<MutatorDescriptor> Descriptors { get; } = [s_hash, s_reference, s_member];

    public IReadOnlyList<SyntaxKind> Kinds { get; } = [SyntaxKind.ReturnStatement, SyntaxKind.ArrowExpressionClause];

    public bool RequiresTypeCheck => true;

    public void Mutate(SyntaxNode node, SemanticModel model, List<MutationCandidate> output, CancellationToken cancellationToken)
    {
        if (PropertyMutator.Returned(node, model, cancellationToken) is not var (value, method))
        {
            return;
        }

        if (method.Name == "GetHashCode" && method.ReturnType.SpecialType == SpecialType.System_Int32 && !method.IsStatic && method.Parameters.Length <= 1)
        {
            ExpressionSyntax subject = method.Parameters.Length == 0 ? ThisExpression() : IdentifierName(method.Parameters[0].Name);
            ExpressionSyntax identity = InvocationExpression(
                ParseExpression("global::System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode"),
                ArgumentList(SingletonSeparatedList(Argument(subject))));
            output.Add(new(value, identity, s_hash.Id, s_hash.Description));
        }
        else if (method.ReturnType.SpecialType == SpecialType.System_Boolean && method.Name is "Equals" or "op_Equality")
        {
            MutateEquals(value, method, output);
        }
    }

    private static void MutateEquals(ExpressionSyntax value, IMethodSymbol method, List<MutationCandidate> output)
    {
        if (value is not LiteralExpressionSyntax && Sides(method) is var (left, right))
        {
            ExpressionSyntax references = InvocationExpression(
                ParseExpression("global::System.Object.ReferenceEquals"), ArgumentList(SeparatedList([Argument(left), Argument(right)])));
            output.Add(new(value, references, s_reference.Id, s_reference.Description));
        }

        foreach (ExpressionSyntax conjunct in Conjuncts(value))
        {
            // Without its type test or null check, Equals would throw or not compile: that is not a forgotten member.
            if (conjunct is not (IsPatternExpressionSyntax or LiteralExpressionSyntax) && !conjunct.IsKind(SyntaxKind.IsExpression) && !ComparesToNull(conjunct))
            {
                output.Add(new(conjunct, LiteralExpression(SyntaxKind.TrueLiteralExpression), s_member.Id, s_member.Description));
            }
        }
    }

    /// <summary>The two objects compared, when they are references: a struct is never the same object twice.</summary>
    private static (ExpressionSyntax Left, ExpressionSyntax Right)? Sides(IMethodSymbol method)
    {
        if (method.Parameters.Length == 2 && method.Parameters.All(p => p.Type.IsReferenceType))
        {
            return (IdentifierName(method.Parameters[0].Name), IdentifierName(method.Parameters[1].Name));
        }

        return method.Parameters.Length == 1 && !method.IsStatic && method.ContainingType.IsReferenceType
            ? (ThisExpression(), IdentifierName(method.Parameters[0].Name))
            : null;
    }

    private static IEnumerable<ExpressionSyntax> Conjuncts(ExpressionSyntax value)
    {
        switch (value)
        {
            case ParenthesizedExpressionSyntax parenthesized when parenthesized.Expression.IsKind(SyntaxKind.LogicalAndExpression):
                return Conjuncts(parenthesized.Expression);
            case BinaryExpressionSyntax binary when binary.IsKind(SyntaxKind.LogicalAndExpression):
                return Conjuncts(binary.Left).Concat(Conjuncts(binary.Right));
            default:
                // A single comparison is the whole of Equals: "always equal" is the return mutators' business.
                return value.Parent is BinaryExpressionSyntax || value.Parent is ParenthesizedExpressionSyntax ? [value] : [];
        }
    }

    private static bool ComparesToNull(ExpressionSyntax expression) =>
        expression.DescendantNodesAndSelf().Any(n => n.IsKind(SyntaxKind.NullLiteralExpression));
}
