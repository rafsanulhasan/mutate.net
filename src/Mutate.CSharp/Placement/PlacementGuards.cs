using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace MutateNet.CSharp.Placement;

/// <summary>
/// Rules that decide, before any code is generated, whether a mutation can be placed behind a runtime
/// switch. Rejecting here is far cheaper than a compile-error rollback round later.
/// </summary>
internal static class PlacementGuards
{
    /// <summary>
    /// True when the node sits where the language demands a compile-time constant (attribute arguments,
    /// const declarations, default parameter values, case labels, patterns, enum values, nameof, ...).
    /// A runtime switch cannot be placed there.
    /// </summary>
    public static bool IsInConstantContext(SyntaxNode node)
    {
        for (SyntaxNode? current = node; current is not null; current = current.Parent)
        {
            switch (current)
            {
                case WhenClauseSyntax:
                    return false; // the guard of a pattern case is ordinary code
                case AttributeSyntax or AttributeArgumentSyntax or AttributeListSyntax:
                case PatternSyntax:
                case SwitchLabelSyntax:
                case InterpolationAlignmentClauseSyntax or InterpolationFormatClauseSyntax:
                case EnumMemberDeclarationSyntax:
                    return true;
                case GotoStatementSyntax goTo when goTo.IsKind(SyntaxKind.GotoCaseStatement):
                    return true;
                case EqualsValueClauseSyntax { Parent: ParameterSyntax }:
                    return true;
                case LocalDeclarationStatementSyntax local:
                    return local.IsConst;
                case FieldDeclarationSyntax field:
                    return field.Modifiers.Any(SyntaxKind.ConstKeyword) || field.Modifiers.Any(SyntaxKind.FixedKeyword);
                case InvocationExpressionSyntax { Expression: IdentifierNameSyntax { Identifier.ValueText: "nameof" } }:
                    return true;
                case StatementSyntax or MemberDeclarationSyntax:
                    return false;
            }
        }

        return false;
    }

    /// <summary>
    /// True when the node declares a variable (out var, pattern designations, deconstruction). Placing it
    /// would duplicate the declaration in two branches, or hide it from code that follows.
    /// </summary>
    public static bool DeclaresVariables(SyntaxNode node)
    {
        foreach (SyntaxNode descendant in node.DescendantNodesAndSelf(static n => n is not AnonymousFunctionExpressionSyntax))
        {
            if (descendant is VariableDesignationSyntax or DeclarationExpressionSyntax or VariableDeclaratorSyntax)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// True when every declaration in the node is an out argument (<c>out var v</c>, <c>out int n</c>, <c>out _</c>):
    /// those are assigned whenever the call runs, whatever the expression's value.
    /// </summary>
    public static bool DeclaresOnlyOutVariables(SyntaxNode node)
    {
        foreach (SyntaxNode descendant in node.DescendantNodesAndSelf(static n => n is not AnonymousFunctionExpressionSyntax))
        {
            switch (descendant)
            {
                case DeclarationExpressionSyntax { Parent: ArgumentSyntax argument } when argument.RefKindKeyword.IsKind(SyntaxKind.OutKeyword):
                case VariableDesignationSyntax { Parent: DeclarationExpressionSyntax { Parent: ArgumentSyntax outer } } when outer.RefKindKeyword.IsKind(SyntaxKind.OutKeyword):
                    break;
                case VariableDesignationSyntax or DeclarationExpressionSyntax or VariableDeclaratorSyntax:
                    return false;
            }
        }

        return true;
    }

    /// <summary>
    /// True when the expression is a piece of a <c>?.</c> chain (it starts with <c>.Name</c> or <c>[i]</c>
    /// bound to a receiver outside it). Such a piece cannot be wrapped in a conditional.
    /// </summary>
    public static bool HasUnboundConditionalAccess(SyntaxNode node)
    {
        foreach (SyntaxNode descendant in node.DescendantNodesAndSelf())
        {
            if (descendant is MemberBindingExpressionSyntax or ElementBindingExpressionSyntax)
            {
                // Bound inside the node only if a conditional access between it and the node owns it.
                bool boundInside = false;
                for (SyntaxNode? parent = descendant.Parent; parent is not null && parent != node.Parent; parent = parent.Parent)
                {
                    if (parent is ConditionalAccessExpressionSyntax access && access.WhenNotNull.Span.Contains(descendant.Span))
                    {
                        boundInside = parent.Span.Start >= node.Span.Start && parent.Span.End <= node.Span.End;
                        break;
                    }
                }

                if (!boundInside)
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>True when an expression can be replaced by a parenthesized conditional at its position.</summary>
    public static bool CanPlaceAsExpression(ExpressionSyntax expression, SemanticModel model, CancellationToken cancellationToken)
    {
        switch (expression.Parent)
        {
            case ArgumentSyntax argument when !argument.RefKindKeyword.IsKind(SyntaxKind.None):
            case RefExpressionSyntax:
            case ForStatementSyntax loop when loop.Condition == expression:
                break;
            case ForStatementSyntax loop when loop.Incrementors.Contains(expression):
                // An incrementor must be a statement expression: the placer passes the switch to a call, which
                // needs a value.
                if (model.GetTypeInfo(expression, cancellationToken).Type is null or { SpecialType: SpecialType.System_Void })
                {
                    return false;
                }

                break;
            case ForStatementSyntax: // initializers must be statement expressions
                return false;
            case ArrowExpressionClauseSyntax or AnonymousFunctionExpressionSyntax
                when IsStatementExpression(expression) && IsVoidBody(expression.Parent, model, cancellationToken):
                // A void-returning arrow body must be a statement expression, and a conditional is not one.
                return false;
            case AssignmentExpressionSyntax assignment when assignment.Left == expression:
                return false;
        }

        return !HasUnboundConditionalAccess(expression);
    }

    /// <summary>
    /// True when the expression is the whole body of a void lambda or member and has a value, so that a call that takes
    /// the value can switch it (<see cref="MutationShape.Discard"/>).
    /// </summary>
    public static bool CanDiscardValue(ExpressionSyntax expression, SemanticModel model, CancellationToken cancellationToken) =>
        expression.Parent is ArrowExpressionClauseSyntax or AnonymousFunctionExpressionSyntax
        && IsVoidBody(expression.Parent, model, cancellationToken)
        && model.GetTypeInfo(expression, cancellationToken).Type is not (null or { SpecialType: SpecialType.System_Void })
        && !HasUnboundConditionalAccess(expression);

    /// <summary>True when the expression sits in a lambda that is converted to an expression tree.</summary>
    public static bool IsInExpressionTree(SyntaxNode node, SemanticModel model, CancellationToken cancellationToken)
    {
        for (SyntaxNode? current = node.Parent; current is not null; current = current.Parent)
        {
            if (current is AnonymousFunctionExpressionSyntax lambda)
            {
                ITypeSymbol? converted = model.GetTypeInfo(lambda, cancellationToken).ConvertedType;
                if (converted is INamedTypeSymbol { Name: "Expression", ContainingNamespace: { } ns }
                    && ns.ToDisplayString() == "System.Linq.Expressions")
                {
                    return true;
                }
            }
            else if (current is MemberDeclarationSyntax)
            {
                return false;
            }
        }

        return false;
    }

    /// <summary>True when an expression body produces no value (void, or an async method returning plain Task/ValueTask).</summary>
    private static bool IsVoidBody(SyntaxNode body, SemanticModel model, CancellationToken cancellationToken)
    {
        ISymbol? symbol = body switch
        {
            AnonymousFunctionExpressionSyntax lambda => model.GetSymbolInfo(lambda, cancellationToken).Symbol,
            ArrowExpressionClauseSyntax { Parent: { } owner } => owner is PropertyDeclarationSyntax or IndexerDeclarationSyntax
                ? null // getters always return a value
                : model.GetDeclaredSymbol(owner, cancellationToken),
            _ => null,
        };

        if (symbol is not IMethodSymbol method)
        {
            return false;
        }

        if (method.ReturnsVoid)
        {
            return true;
        }

        return method.IsAsync
            && method.ReturnType is INamedTypeSymbol { IsGenericType: false, Name: "Task" or "ValueTask" };
    }

    private static bool IsStatementExpression(ExpressionSyntax expression) =>
        expression is AssignmentExpressionSyntax or InvocationExpressionSyntax or AwaitExpressionSyntax
            or BaseObjectCreationExpressionSyntax
            || expression.IsKind(SyntaxKind.PreIncrementExpression) || expression.IsKind(SyntaxKind.PreDecrementExpression)
            || expression.IsKind(SyntaxKind.PostIncrementExpression) || expression.IsKind(SyntaxKind.PostDecrementExpression);
}
