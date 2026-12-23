using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using MutateNet.Core;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace MutateNet.CSharp.Mutators.Property;

/// <summary>
/// For property-based tests: breaks the laws such tests state (round trips, inverses, commutativity, ordering) by
/// swapping two arguments of one type, the operands of <c>-</c>, <c>/</c>, <c>%</c> and string <c>+</c>, and the
/// sides of a comparison.
/// </summary>
internal sealed class AlgebraMutator : IMutator
{
    private static readonly MutatorDescriptor s_arguments = PropertyMutator.Descriptor("algebra.swap-arguments", "f(a, b) → f(b, a), for two arguments of one type");
    private static readonly MutatorDescriptor s_operands = PropertyMutator.Descriptor("algebra.swap-operands", "a - b → b - a (also /, % and string +)");
    private static readonly MutatorDescriptor s_compare = PropertyMutator.Descriptor("algebra.reverse-compare", "a.CompareTo(b) → b.CompareTo(a)");

    // Methods whose result does not depend on the order (or, for Combine, should not matter to anyone).
    private static readonly HashSet<string> s_symmetric = new(StringComparer.Ordinal)
    {
        "Min", "Max", "MinMagnitude", "MaxMagnitude", "BigMul", "Equals", "ReferenceEquals", "SequenceEqual", "SetEquals", "Combine", "Swap", "Hypot",
        "GreatestCommonDivisor", "Gcd", "GCD", "Lcm", "LCM",
    };

    public IReadOnlyList<MutatorDescriptor> Descriptors { get; } = [s_arguments, s_operands, s_compare];

    public IReadOnlyList<SyntaxKind> Kinds { get; } =
    [
        SyntaxKind.InvocationExpression, SyntaxKind.ObjectCreationExpression, SyntaxKind.ImplicitObjectCreationExpression,
        SyntaxKind.SubtractExpression, SyntaxKind.DivideExpression, SyntaxKind.ModuloExpression, SyntaxKind.AddExpression,
    ];

    public bool RequiresTypeCheck => true;

    public void Mutate(SyntaxNode node, SemanticModel model, List<MutationCandidate> output, CancellationToken cancellationToken)
    {
        switch (node)
        {
            case BinaryExpressionSyntax binary:
                SwapOperands(binary, model, output, cancellationToken);
                break;
            case InvocationExpressionSyntax invocation when !PropertyMutator.IsConditional(invocation):
                if (!ReverseCompare(invocation, model, output, cancellationToken))
                {
                    SwapArguments(invocation, invocation.ArgumentList, model, output, cancellationToken);
                }

                break;
            case BaseObjectCreationExpressionSyntax { ArgumentList: { } arguments } creation:
                SwapArguments(creation, arguments, model, output, cancellationToken);
                break;
        }
    }

    private static void SwapOperands(BinaryExpressionSyntax binary, SemanticModel model, List<MutationCandidate> output, CancellationToken cancellationToken)
    {
        ITypeSymbol? left = model.GetTypeInfo(binary.Left, cancellationToken).Type;
        ITypeSymbol? right = model.GetTypeInfo(binary.Right, cancellationToken).Type;
        if (left is null || !SymbolEqualityComparer.Default.Equals(left, right) || SyntaxFactory.AreEquivalent(binary.Left, binary.Right)
            || (binary.IsKind(SyntaxKind.AddExpression) && left.SpecialType != SpecialType.System_String))
        {
            return;
        }

        BinaryExpressionSyntax replacement = BinaryExpression(
            binary.Kind(), PropertyMutator.Operand(binary.Right), binary.OperatorToken.WithoutTrivia(), PropertyMutator.Operand(binary.Left));
        output.Add(new(binary, replacement, s_operands.Id, s_operands.Description));
    }

    private static bool ReverseCompare(InvocationExpressionSyntax invocation, SemanticModel model, List<MutationCandidate> output, CancellationToken cancellationToken)
    {
        if (invocation.Expression is not MemberAccessExpressionSyntax { Name.Identifier.ValueText: "CompareTo" } access
            || invocation.ArgumentList.Arguments is not [{ NameColon: null } argument])
        {
            return false;
        }

        if (SymbolEqualityComparer.Default.Equals(model.GetTypeInfo(access.Expression, cancellationToken).Type, model.GetTypeInfo(argument.Expression, cancellationToken).Type))
        {
            InvocationExpressionSyntax replacement = InvocationExpression(
                MemberAccessExpression(SyntaxKind.SimpleMemberAccessExpression, PropertyMutator.Operand(argument.Expression), IdentifierName("CompareTo")),
                ArgumentList(SingletonSeparatedList(Argument(access.Expression.WithoutTrivia()))));
            output.Add(new(invocation, replacement, s_compare.Id, s_compare.Description));
        }

        return true;
    }

    private static void SwapArguments(ExpressionSyntax call, ArgumentListSyntax list, SemanticModel model, List<MutationCandidate> output, CancellationToken cancellationToken)
    {
        SeparatedSyntaxList<ArgumentSyntax> arguments = list.Arguments;
        if (arguments.Count < 2
            || model.GetSymbolInfo(call, cancellationToken).Symbol is not IMethodSymbol method
            || s_symmetric.Contains(method.Name)
            || IsException(method.ContainingType))
        {
            return;
        }

        for (int i = 0; i + 1 < arguments.Count && i + 1 < method.Parameters.Length; i++)
        {
            ArgumentSyntax first = arguments[i];
            ArgumentSyntax second = arguments[i + 1];
            if (first.NameColon is not null || second.NameColon is not null)
            {
                return;
            }

            if (!first.RefKindKeyword.IsKind(SyntaxKind.None) || !second.RefKindKeyword.IsKind(SyntaxKind.None)
                || method.Parameters[i + 1].IsParams
                || !SymbolEqualityComparer.Default.Equals(method.Parameters[i].Type, method.Parameters[i + 1].Type)
                || method.Parameters[i].Type.SpecialType == SpecialType.System_Object
                || SyntaxFactory.AreEquivalent(first, second))
            {
                continue;
            }

            ArgumentListSyntax swapped = list.WithArguments(arguments
                .Replace(first, first.WithExpression(second.Expression.WithTriviaFrom(first.Expression)))
                .RemoveAt(i + 1)
                .Insert(i + 1, second.WithExpression(first.Expression.WithTriviaFrom(second.Expression))));
            SyntaxNode replacement = call switch
            {
                InvocationExpressionSyntax invocation => invocation.WithArgumentList(swapped),
                ObjectCreationExpressionSyntax creation => creation.WithArgumentList(swapped),
                // new(b, a) has no type of its own to compare with the original's, so the replacement names it.
                _ => ObjectCreationExpression(
                    ParseTypeName(method.ContainingType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)),
                    swapped,
                    ((ImplicitObjectCreationExpressionSyntax)call).Initializer),
            };
            output.Add(new(call, replacement.WithoutTrivia(), s_arguments.Id, s_arguments.Description));
            return;
        }
    }

    /// <summary>Exceptions take a message and a parameter name: swapping them says nothing about the code.</summary>
    private static bool IsException(INamedTypeSymbol type)
    {
        for (INamedTypeSymbol? current = type; current is not null; current = current.BaseType)
        {
            if (current is { Name: "Exception", ContainingNamespace: { Name: "System", ContainingNamespace.IsGlobalNamespace: true } })
            {
                return true;
            }
        }

        return false;
    }
}
