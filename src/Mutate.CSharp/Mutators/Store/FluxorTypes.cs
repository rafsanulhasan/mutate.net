using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace MutateNet.CSharp.Mutators.Store;

/// <summary>
/// The parts of a Fluxor store the mutators look for, by name: the tool itself does not reference Fluxor. The syntax is
/// asked first, so that a project without Fluxor pays next to nothing.
/// </summary>
internal static class FluxorTypes
{
    private const string Namespace = "Fluxor";

    /// <summary>
    /// The state parameter of the reducer whose code <paramref name="node"/> is part of, or null when it is not in a reducer:
    /// a <c>[ReducerMethod]</c>, an override of <c>Reducer&lt;TState, TAction&gt;.Reduce</c> or an implementation of
    /// <c>IReducer&lt;TState&gt;.Reduce</c>.
    /// </summary>
    public static IParameterSymbol? ReducedState(SyntaxNode node, SemanticModel model, CancellationToken cancellationToken)
    {
        if (Owner(node) is not { ParameterList.Parameters.Count: 1 or 2 } method || !(HasAttribute(method, "ReducerMethod") || method.Identifier.ValueText == "Reduce"))
        {
            return null;
        }

        return model.GetDeclaredSymbol(method, cancellationToken) is { } symbol
            && (HasFluxorAttribute(symbol, "ReducerMethodAttribute") || (symbol.Parameters.Length == 2 && IsMemberOf(symbol.ContainingType, "Reducer", "IReducer")))
            && SymbolEqualityComparer.Default.Equals(symbol.Parameters[0].Type, symbol.ReturnType)
                ? symbol.Parameters[0]
                : null;
    }

    /// <summary>True for a method that Fluxor runs as an effect: an <c>[EffectMethod]</c> or an override of <c>Effect&lt;TAction&gt;.HandleAsync</c>.</summary>
    public static bool IsEffect(MethodDeclarationSyntax method, SemanticModel model, CancellationToken cancellationToken) =>
        (HasAttribute(method, "EffectMethod") || method.Identifier.ValueText == "HandleAsync")
        && model.GetDeclaredSymbol(method, cancellationToken) is { } symbol
        && (HasFluxorAttribute(symbol, "EffectMethodAttribute") || (symbol.Parameters.Length == 2 && IsMemberOf(symbol.ContainingType, "Effect", "IEffect")));

    /// <summary>True for a <c>MayDispatchAction</c> of a Fluxor middleware.</summary>
    public static bool IsMayDispatchAction(MethodDeclarationSyntax method, SemanticModel model, CancellationToken cancellationToken) =>
        method is { Identifier.ValueText: "MayDispatchAction", ParameterList.Parameters.Count: 1 }
        && model.GetDeclaredSymbol(method, cancellationToken) is { } symbol && IsMemberOf(symbol.ContainingType, "Middleware", "IMiddleware");

    /// <summary>True for a call of <c>IDispatcher.Dispatch</c>.</summary>
    public static bool IsDispatch(InvocationExpressionSyntax invocation, SemanticModel model, CancellationToken cancellationToken) =>
        invocation is { Expression: MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Dispatch" }, ArgumentList.Arguments.Count: 1 }
        && model.GetSymbolInfo(invocation, cancellationToken).Symbol is IMethodSymbol { ReturnsVoid: true } method
        && IsFluxor(method.ContainingType, "IDispatcher", "Dispatcher");

    /// <summary>The method whose own code holds <paramref name="node"/>; null for the code of a lambda or a local function.</summary>
    public static MethodDeclarationSyntax? Owner(SyntaxNode node) =>
        node.Ancestors().FirstOrDefault(n => n is AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax or MemberDeclarationSyntax) as MethodDeclarationSyntax;

    private static bool HasAttribute(MethodDeclarationSyntax method, string name) => method.AttributeLists.SelectMany(l => l.Attributes).Any(a =>
    {
        string written = (a.Name is QualifiedNameSyntax qualified ? qualified.Right : a.Name).ToString();
        return written == name || written == name + "Attribute" || written.EndsWith("::" + name, StringComparison.Ordinal);
    });

    private static bool HasFluxorAttribute(IMethodSymbol method, string name) => method.GetAttributes().Any(a => IsFluxor(a.AttributeClass, name));

    private static bool IsMemberOf(INamedTypeSymbol type, string baseClass, string implemented)
    {
        for (INamedTypeSymbol? current = type.BaseType; current is not null; current = current.BaseType)
        {
            if (IsFluxor(current, baseClass))
            {
                return true;
            }
        }

        return type.AllInterfaces.Any(i => IsFluxor(i, implemented));
    }

    private static bool IsFluxor(INamedTypeSymbol? type, params ReadOnlySpan<string> names) =>
        type is not null && names.Contains(type.Name) && type.ContainingNamespace is { Name: Namespace, ContainingNamespace.IsGlobalNamespace: true };
}
