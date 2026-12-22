using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using MutateNet.Core;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace MutateNet.CSharp.Mutators.Property;

/// <summary>
/// For regression tests that pin results to a hash (<c>Check.Hash</c>): small numeric drift. Rounding is dropped or
/// goes the other way at the midpoint, and a returned <c>double</c> loses the precision a <c>float</c> does not have.
/// </summary>
internal sealed class RegressionMutator : IMutator
{
    private static readonly MutatorDescriptor s_round = PropertyMutator.Descriptor("regression.remove-rounding", "Math.Round(x, n) → x");
    private static readonly MutatorDescriptor s_midpoint = PropertyMutator.Descriptor("regression.midpoint-rounding", "MidpointRounding.ToEven ↔ AwayFromZero");
    private static readonly MutatorDescriptor s_precision = PropertyMutator.Descriptor("regression.single-precision", "return a double → return it rounded to a float");

    public IReadOnlyList<MutatorDescriptor> Descriptors { get; } = [s_round, s_midpoint, s_precision];

    public IReadOnlyList<SyntaxKind> Kinds { get; } =
        [SyntaxKind.InvocationExpression, SyntaxKind.SimpleMemberAccessExpression, SyntaxKind.ReturnStatement, SyntaxKind.ArrowExpressionClause];

    public bool RequiresTypeCheck => true;

    public void Mutate(SyntaxNode node, SemanticModel model, List<MutationCandidate> output, CancellationToken cancellationToken)
    {
        switch (node)
        {
            case InvocationExpressionSyntax invocation:
                if (invocation.ArgumentList.Arguments is [{ NameColon: null } number, ..]
                    && model.GetSymbolInfo(invocation, cancellationToken).Symbol is IMethodSymbol { Name: "Round", IsStatic: true } method
                    && PropertyMutator.MetadataName(method.ContainingType) is "System.Math" or "System.MathF" or "System.Decimal" or "System.Double")
                {
                    output.Add(new(invocation, PropertyMutator.Operand(number.Expression), s_round.Id, s_round.Description));
                }

                break;

            case MemberAccessExpressionSyntax { Name.Identifier.ValueText: "ToEven" or "AwayFromZero" } access
                when model.GetSymbolInfo(access, cancellationToken).Symbol is IFieldSymbol { ContainingType: { Name: "MidpointRounding" } }:
                string other = access.Name.Identifier.ValueText == "ToEven" ? "AwayFromZero" : "ToEven";
                output.Add(new(access, access.WithName(IdentifierName(other)).WithoutTrivia(), s_midpoint.Id, s_midpoint.Description));
                break;

            case ReturnStatementSyntax or ArrowExpressionClauseSyntax:
                if (PropertyMutator.Returned(node, model, cancellationToken) is var (value, _)
                    && value is not (LiteralExpressionSyntax or SwitchExpressionSyntax)
                    && model.GetTypeInfo(value, cancellationToken) is { Type.SpecialType: SpecialType.System_Double })
                {
                    ExpressionSyntax narrowed = Cast(SyntaxKind.DoubleKeyword, Cast(SyntaxKind.FloatKeyword, ParenthesizedExpression(value.WithoutTrivia())));
                    output.Add(new(value, narrowed, s_precision.Id, s_precision.Description));
                }

                break;
        }
    }

    private static CastExpressionSyntax Cast(SyntaxKind type, ExpressionSyntax value) => CastExpression(PredefinedType(Token(type)), value);
}
