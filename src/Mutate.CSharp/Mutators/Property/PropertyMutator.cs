using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using MutateNet.Core;

namespace MutateNet.CSharp.Mutators.Property;

/// <summary>What the mutators for FsCheck and CsCheck tests (<c>property.*</c>) share.</summary>
internal static class PropertyMutator
{
    /// <summary>A descriptor that no profile turns on: <see cref="TestLibraryMutators"/> does, by the tests it finds.</summary>
    public static MutatorDescriptor Descriptor(string id, string description) => new("property." + id, "property", description) { NeedsTestLibrary = true };

    /// <summary>The value of <c>return x;</c> or of an expression body, with the member that returns it; null for anything else.</summary>
    public static (ExpressionSyntax Value, IMethodSymbol Method)? Returned(SyntaxNode node, SemanticModel model, CancellationToken cancellationToken)
    {
        ExpressionSyntax? value = node switch
        {
            ReturnStatementSyntax { Expression: { } expression } => expression,
            ArrowExpressionClauseSyntax arrow => arrow.Expression,
            _ => null,
        };

        if (value is null or RefExpressionSyntax or ThrowExpressionSyntax || EnclosingMethod(node, model, cancellationToken) is not { ReturnsVoid: false } method)
        {
            return null;
        }

        return (value, method);
    }

    /// <summary>The method, accessor or operator a node belongs to; null inside a lambda or a local function.</summary>
    public static IMethodSymbol? EnclosingMethod(SyntaxNode node, SemanticModel model, CancellationToken cancellationToken)
    {
        for (SyntaxNode? current = node.Parent; current is not null; current = current.Parent)
        {
            switch (current)
            {
                case AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax:
                    return null;
                case BaseMethodDeclarationSyntax or AccessorDeclarationSyntax:
                    return model.GetDeclaredSymbol(current, cancellationToken) as IMethodSymbol;
                case BasePropertyDeclarationSyntax:
                    return (model.GetDeclaredSymbol(current, cancellationToken) as IPropertySymbol)?.GetMethod;
                case BaseTypeDeclarationSyntax:
                    return null;
            }
        }

        return null;
    }

    /// <summary>The full name of a type's definition, such as <c>System.Collections.Generic.List`1</c>.</summary>
    public static string MetadataName(ITypeSymbol type) =>
        type.OriginalDefinition is { } definition ? $"{definition.ContainingNamespace?.ToDisplayString()}.{definition.MetadataName}" : "";

    /// <summary>An operand safe to put before a dot or an operator.</summary>
    public static ExpressionSyntax Operand(ExpressionSyntax expression)
    {
        ExpressionSyntax bare = expression.WithoutTrivia();
        return bare is IdentifierNameSyntax or MemberAccessExpressionSyntax or ThisExpressionSyntax or InvocationExpressionSyntax
            or ElementAccessExpressionSyntax or ParenthesizedExpressionSyntax or LiteralExpressionSyntax
            ? bare
            : SyntaxFactory.ParenthesizedExpression(bare);
    }

    /// <summary>True for a call through <c>?.</c>, whose receiver is not part of the invocation.</summary>
    public static bool IsConditional(InvocationExpressionSyntax invocation) =>
        invocation.Expression.DescendantNodesAndSelf().Any(n => n is MemberBindingExpressionSyntax or ElementBindingExpressionSyntax);
}
