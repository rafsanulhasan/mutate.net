using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using MutateNet.Core;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace MutateNet.CSharp.Mutators.Property;

/// <summary>
/// For metamorphic tests, which do something in two ways or two orders and compare: swaps the first two neighbouring
/// statements of a block where one writes what the other uses, so their order counts.
/// </summary>
internal sealed class MetamorphicMutator : IMutator
{
    private static readonly MutatorDescriptor s_swap = PropertyMutator.Descriptor("metamorphic.swap-statements", "swap two neighbouring statements that use the same state");

    public IReadOnlyList<MutatorDescriptor> Descriptors { get; } = [s_swap];

    public IReadOnlyList<SyntaxKind> Kinds { get; } = [SyntaxKind.Block];

    public bool RequiresTypeCheck => false;

    public void Mutate(SyntaxNode node, SemanticModel model, List<MutationCandidate> output, CancellationToken cancellationToken)
    {
        var block = (BlockSyntax)node;
        SyntaxList<StatementSyntax> statements = block.Statements;
        for (int i = 0; i + 1 < statements.Count; i++)
        {
            if (statements[i] is ExpressionStatementSyntax first && statements[i + 1] is ExpressionStatementSyntax second
                && !SyntaxFactory.AreEquivalent(first, second)
                && !DeclaresVariables(first) && !DeclaresVariables(second)
                && (Uses(second, Written(first, model, cancellationToken), model, cancellationToken)
                    || Uses(first, Written(second, model, cancellationToken), model, cancellationToken)))
            {
                BlockSyntax swapped = block.WithStatements(List(
                    [.. statements.Take(i), second, first, .. statements.Skip(i + 2)]));
                output.Add(new(block, swapped, s_swap.Id, s_swap.Description));
                return; // a mutant is known by its place, and the place is the block
            }
        }
    }

    /// <summary>What a statement changes: the variable, field or property it assigns, or the object it calls a method on.</summary>
    private static ISymbol? Written(ExpressionStatementSyntax statement, SemanticModel model, CancellationToken cancellationToken)
    {
        ExpressionSyntax? target = statement.Expression switch
        {
            AssignmentExpressionSyntax assignment => assignment.Left,
            PostfixUnaryExpressionSyntax unary => unary.Operand,
            PrefixUnaryExpressionSyntax unary => unary.Operand,
            InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax access } => access.Expression,
            _ => null,
        };

        while (target is not null)
        {
            switch (target)
            {
                case MemberAccessExpressionSyntax { Expression: ThisExpressionSyntax } own:
                    return model.GetSymbolInfo(own, cancellationToken).Symbol;
                case MemberAccessExpressionSyntax access:
                    target = access.Expression;
                    break;
                case ElementAccessExpressionSyntax element:
                    target = element.Expression;
                    break;
                case IdentifierNameSyntax name:
                    return model.GetSymbolInfo(name, cancellationToken).Symbol is ILocalSymbol or IFieldSymbol or IPropertySymbol or IParameterSymbol
                        ? model.GetSymbolInfo(name, cancellationToken).Symbol
                        : null;
                default:
                    return null;
            }
        }

        return null;
    }

    private static bool Uses(ExpressionStatementSyntax statement, ISymbol? symbol, SemanticModel model, CancellationToken cancellationToken) =>
        symbol is not null && statement.DescendantNodes().OfType<IdentifierNameSyntax>()
            .Any(n => n.Identifier.ValueText == symbol.Name && SymbolEqualityComparer.Default.Equals(model.GetSymbolInfo(n, cancellationToken).Symbol, symbol));

    private static bool DeclaresVariables(SyntaxNode node) =>
        node.DescendantNodes(n => n is not AnonymousFunctionExpressionSyntax).Any(n => n is SingleVariableDesignationSyntax);
}
