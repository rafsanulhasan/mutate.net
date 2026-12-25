using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace MutateNet.CSharp.Placement;

/// <summary>
/// Finds the mutants that keep code from filling a static field the first time it is needed, such as
/// <c>s_table ??= Load();</c> removed.
/// </summary>
/// <remarks>
/// A process that filled the field before shows no difference, so in a warm test host such a mutant survives or not depending on
/// what ran there earlier. The coverage pass does not see it either: the statement runs as often in every run, and only the
/// code it calls runs less.
/// </remarks>
internal static class LazyStaticState
{
    /// <summary>
    /// True when <paramref name="mutated"/> holds such code, or is part of what decides whether the field is filled. The code that
    /// fills it is not meant: it runs once, which the coverage pass does see.
    /// </summary>
    public static bool IsKeptFromFilling(SyntaxNode mutated, SemanticModel model, CancellationToken cancellationToken)
    {
        // A lambda or local function has calls of its own; whether they come first says nothing about this code.
        foreach (SyntaxNode node in mutated.DescendantNodesAndSelf(n => n is not (AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax)))
        {
            if (Fills(node, model, cancellationToken))
            {
                return true;
            }
        }

        foreach (SyntaxNode node in mutated.Ancestors().TakeWhile(a => a is not (AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax or MemberDeclarationSyntax)))
        {
            if (Decides(node)?.Span.Contains(mutated.Span) == true && Fills(node, model, cancellationToken))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The part of a node that says whether the rest of it runs.</summary>
    private static ExpressionSyntax? Decides(SyntaxNode node) => node switch
    {
        IfStatementSyntax @if => @if.Condition,
        BinaryExpressionSyntax coalesce when coalesce.IsKind(SyntaxKind.CoalesceExpression) => coalesce.Left,
        ConditionalExpressionSyntax conditional => conditional.Condition,
        _ => null,
    };

    private static bool Fills(SyntaxNode node, SemanticModel model, CancellationToken cancellationToken)
    {
        if (node is AssignmentExpressionSyntax assignment && assignment.IsKind(SyntaxKind.CoalesceAssignmentExpression))
        {
            return StaticState(assignment.Left, model, cancellationToken) is not null;
        }

        if (Decides(node) is not { } condition)
        {
            return false;
        }

        // if (s_table == null) { s_table = Load(); }, s_table ?? (s_table = Load()), and the same with a flag.
        AssignmentExpressionSyntax[] assignments = [.. node.DescendantNodes().OfType<AssignmentExpressionSyntax>().Where(a => !condition.Span.Contains(a.Span))];
        if (assignments.Length == 0)
        {
            return false;
        }

        var read = condition.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>()
            .Select(n => StaticState(n, model, cancellationToken))
            .OfType<ISymbol>()
            .ToHashSet(SymbolEqualityComparer.Default);
        return read.Count > 0 && assignments.Any(a => StaticState(a.Left, model, cancellationToken) is { } filled && read.Contains(filled));
    }

    private static ISymbol? StaticState(ExpressionSyntax expression, SemanticModel model, CancellationToken cancellationToken) =>
        model.GetSymbolInfo(expression, cancellationToken).Symbol is { IsStatic: true } symbol and (IFieldSymbol { IsConst: false } or IPropertySymbol) ? symbol : null;
}
