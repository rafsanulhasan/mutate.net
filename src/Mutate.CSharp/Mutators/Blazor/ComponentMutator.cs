using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using MutateNet.Core;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace MutateNet.CSharp.Mutators.Blazor;

/// <summary>
/// Mutates the C# of Blazor components, in <c>@code</c>, code-behind and plain classes: callbacks that are not raised,
/// renders that are not requested, and <c>ShouldRender</c> forced either way. What the statement mutators already
/// remove (<c>StateHasChanged();</c>, <c>await Changed.InvokeAsync(x);</c>) is left to them.
/// </summary>
internal sealed class ComponentMutator : IMutator
{
    private static readonly MutatorDescriptor s_callback = new("blazor.skip-callback", "blazor", "do not raise an EventCallback: Changed.InvokeAsync(x) → Task.CompletedTask");
    private static readonly MutatorDescriptor s_stateHasChanged = new("blazor.skip-state-has-changed", "blazor", "InvokeAsync(StateHasChanged) → InvokeAsync(() => { })");
    private static readonly MutatorDescriptor s_alwaysRender = new("blazor.should-render-true", "blazor", "ShouldRender returns true");
    private static readonly MutatorDescriptor s_neverRender = new("blazor.should-render-false", "blazor", "ShouldRender returns false");

    public IReadOnlyList<MutatorDescriptor> Descriptors { get; } = [s_callback, s_stateHasChanged, s_alwaysRender, s_neverRender];

    public IReadOnlyList<SyntaxKind> Kinds { get; } =
        [SyntaxKind.InvocationExpression, SyntaxKind.ReturnStatement, SyntaxKind.ArrowExpressionClause];

    public bool RequiresTypeCheck => false;

    public void Mutate(SyntaxNode node, SemanticModel model, List<MutationCandidate> output, CancellationToken cancellationToken)
    {
        switch (node)
        {
            case InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Name.Identifier.ValueText: "InvokeAsync" } } invocation
                when !IsRemovableStatement(invocation)
                    && model.GetSymbolInfo(invocation, cancellationToken).Symbol is IMethodSymbol method && BlazorTypes.IsEventCallback(method.ContainingType):
                output.Add(new(invocation, BlazorTypes.CompletedTask, s_callback.Id, s_callback.Description));
                break;

            case InvocationExpressionSyntax { ArgumentList.Arguments: [{ Expression: var argument }] } invocation
                when IsInvokeAsync(invocation.Expression) && IsStateHasChanged(argument)
                    && model.GetSymbolInfo(invocation, cancellationToken).Symbol is IMethodSymbol { Name: "InvokeAsync", Parameters: [{ Type.Name: "Action" }] } dispatch
                    && BlazorTypes.IsComponentBase(dispatch.ContainingType):
                output.Add(new(argument, ParseExpression("(global::System.Action)(() => { })"), s_stateHasChanged.Id, s_stateHasChanged.Description));
                break;

            case ReturnStatementSyntax { Expression: { } returned } when IsShouldRender(node, model, cancellationToken):
                ForceShouldRender(returned, output);
                break;

            case ArrowExpressionClauseSyntax { Parent: MethodDeclarationSyntax, Expression: var value } when IsShouldRender(node, model, cancellationToken):
                ForceShouldRender(value, output);
                break;
        }
    }

    private static void ForceShouldRender(ExpressionSyntax value, List<MutationCandidate> output)
    {
        if (value is LiteralExpressionSyntax)
        {
            return; // bool.* flips it
        }

        // base.ShouldRender() is always true in ComponentBase.
        if (value is not InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Expression: BaseExpressionSyntax } })
        {
            output.Add(new(value, LiteralExpression(SyntaxKind.TrueLiteralExpression), s_alwaysRender.Id, s_alwaysRender.Description));
        }

        output.Add(new(value, LiteralExpression(SyntaxKind.FalseLiteralExpression), s_neverRender.Id, s_neverRender.Description));
    }

    /// <summary>True for a return or arrow body that belongs to an override of <c>ComponentBase.ShouldRender</c> itself, not to a lambda in it.</summary>
    private static bool IsShouldRender(SyntaxNode node, SemanticModel model, CancellationToken cancellationToken)
    {
        SyntaxNode? owner = node.Ancestors().FirstOrDefault(n => n is AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax or MemberDeclarationSyntax);
        return owner is MethodDeclarationSyntax { Identifier.ValueText: "ShouldRender", ParameterList.Parameters.Count: 0 } method
            && method.Modifiers.Any(SyntaxKind.OverrideKeyword)
            && model.GetDeclaredSymbol(method, cancellationToken) is { } symbol && BlazorTypes.IsComponentBase(symbol.ContainingType);
    }

    private static bool IsInvokeAsync(ExpressionSyntax called) => called is IdentifierNameSyntax { Identifier.ValueText: "InvokeAsync" }
        or MemberAccessExpressionSyntax { Expression: ThisExpressionSyntax or BaseExpressionSyntax, Name.Identifier.ValueText: "InvokeAsync" };

    private static bool IsStateHasChanged(ExpressionSyntax argument) => argument switch
    {
        IdentifierNameSyntax name => name.Identifier.ValueText == "StateHasChanged",
        MemberAccessExpressionSyntax { Expression: ThisExpressionSyntax } access => access.Name.Identifier.ValueText == "StateHasChanged",
        ParenthesizedLambdaExpressionSyntax { ExpressionBody: InvocationExpressionSyntax { ArgumentList.Arguments.Count: 0 } call } => IsStateHasChanged(call.Expression),
        _ => false,
    };

    /// <summary>True for <c>x.InvokeAsync();</c> and <c>await x.InvokeAsync();</c>, which the statement mutators remove.</summary>
    private static bool IsRemovableStatement(InvocationExpressionSyntax invocation) =>
        invocation.Parent is ExpressionStatementSyntax or AwaitExpressionSyntax { Parent: ExpressionStatementSyntax };
}

/// <summary>The Blazor types the mutators look for, by name: the tool itself does not reference ASP.NET Core.</summary>
internal static class BlazorTypes
{
    private const string Namespace = "Microsoft.AspNetCore.Components";

    public static ExpressionSyntax CompletedTask { get; } = ParseExpression("global::System.Threading.Tasks.Task.CompletedTask");

    public static bool IsEventCallback(INamedTypeSymbol? type) => type is { Name: "EventCallback" } && type.ContainingNamespace.ToDisplayString() == Namespace;

    public static bool IsComponentBase(INamedTypeSymbol? type)
    {
        for (INamedTypeSymbol? current = type; current is not null; current = current.BaseType)
        {
            if (current.Name == "ComponentBase" && current.ContainingNamespace.ToDisplayString() == Namespace)
            {
                return true;
            }
        }

        return false;
    }
}
