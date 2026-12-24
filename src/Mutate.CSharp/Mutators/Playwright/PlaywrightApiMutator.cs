using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using MutateNet.Core;
using MutateNet.CSharp.Mutators.Blazor;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace MutateNet.CSharp.Mutators.Playwright;

/// <summary>
/// Mutates code that drives a browser with Playwright for .NET (page objects, scrapers, PDF writers): actions that are not
/// done, the opposite assertion or state, and locators that find another element. Statements such as
/// <c>await button.ClickAsync();</c> are left to the statement mutators, which remove them.
/// </summary>
internal sealed class PlaywrightApiMutator : IMutator
{
    private const string Namespace = "Microsoft.Playwright";

    private static readonly MutatorDescriptor s_negate = new("playwright.api.negate-assertion", "playwright", "Expect(x).ToBeVisibleAsync() ↔ Expect(x).Not.ToBeVisibleAsync()");
    private static readonly MutatorDescriptor s_skip = new("playwright.api.skip-action", "playwright", "do not do an action that is returned or passed on: button.ClickAsync() → Task.CompletedTask");
    private static readonly MutatorDescriptor s_action = new("playwright.api.opposite-action", "playwright", "CheckAsync() ↔ UncheckAsync()");
    private static readonly MutatorDescriptor s_state = new("playwright.api.opposite-state", "playwright", "IsVisibleAsync() ↔ IsHiddenAsync(), IsEnabledAsync() ↔ IsDisabledAsync()");
    private static readonly MutatorDescriptor s_element = new("playwright.api.other-element", "playwright", "locator.First ↔ locator.Last");
    private static readonly MutatorDescriptor s_filter = new("playwright.api.drop-filter", "playwright", "locator.Filter(...), locator.And(x) and locator.Or(x) → locator");

    private static readonly Dictionary<string, (string Other, MutatorDescriptor Descriptor)> s_opposites = new(StringComparer.Ordinal)
    {
        ["CheckAsync"] = ("UncheckAsync", s_action),
        ["UncheckAsync"] = ("CheckAsync", s_action),
        ["IsVisibleAsync"] = ("IsHiddenAsync", s_state),
        ["IsHiddenAsync"] = ("IsVisibleAsync", s_state),
        ["IsEnabledAsync"] = ("IsDisabledAsync", s_state),
        ["IsDisabledAsync"] = ("IsEnabledAsync", s_state),
    };

    private static readonly HashSet<string> s_actions = new(StringComparer.Ordinal)
    {
        "BlurAsync", "CheckAsync", "ClearAsync", "ClickAsync", "DblClickAsync", "DispatchEventAsync", "DownAsync", "DragAndDropAsync", "DragToAsync",
        "FillAsync", "FocusAsync", "HoverAsync", "InsertTextAsync", "MoveAsync", "PressAsync", "PressSequentiallyAsync", "ScrollIntoViewIfNeededAsync",
        "SelectTextAsync", "SetCheckedAsync", "SetInputFilesAsync", "TapAsync", "TypeAsync", "UncheckAsync", "UpAsync", "WheelAsync",
    };

    public IReadOnlyList<MutatorDescriptor> Descriptors { get; } = [s_negate, s_skip, s_action, s_state, s_element, s_filter];

    public IReadOnlyList<SyntaxKind> Kinds { get; } = [SyntaxKind.InvocationExpression, SyntaxKind.SimpleMemberAccessExpression];

    public void Mutate(SyntaxNode node, SemanticModel model, List<MutationCandidate> output, CancellationToken cancellationToken)
    {
        // Names first: asking the semantic model about every call of a project would cost far more.
        switch (node)
        {
            case MemberAccessExpressionSyntax { Name.Identifier.ValueText: "First" or "Last" } access
                when model.GetSymbolInfo(access, cancellationToken).Symbol is IPropertySymbol property && IsPlaywright(property.ContainingType, "ILocator"):
                Add(access, access.WithName(IdentifierName(property.Name == "First" ? "Last" : "First")), s_element);
                break;

            case InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax access } invocation:
                string name = access.Name.Identifier.ValueText;
                bool isAssertion = name.StartsWith("To", StringComparison.Ordinal) && name.EndsWith("Async", StringComparison.Ordinal);
                if (!isAssertion && !s_opposites.ContainsKey(name) && !s_actions.Contains(name) && name is not ("Filter" or "And" or "Or"))
                {
                    break;
                }

                if (model.GetSymbolInfo(invocation, cancellationToken).Symbol is not IMethodSymbol method || !IsPlaywright(method.ContainingType))
                {
                    break;
                }

                if (isAssertion)
                {
                    if (method.ContainingType.Name.EndsWith("Assertions", StringComparison.Ordinal))
                    {
                        ExpressionSyntax receiver = access.Expression is MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Not" } negated
                            ? negated.Expression
                            : MemberAccessExpression(SyntaxKind.SimpleMemberAccessExpression, access.Expression, IdentifierName("Not"));
                        Add(invocation, invocation.WithExpression(access.WithExpression(receiver)), s_negate);
                    }

                    break;
                }

                if (name is "Filter" or "And" or "Or")
                {
                    Add(invocation, access.Expression, s_filter);
                    break;
                }

                // The options of the two methods are different types.
                if (s_opposites.TryGetValue(name, out (string Other, MutatorDescriptor Descriptor) opposite)
                    && !method.Parameters.Take(invocation.ArgumentList.Arguments.Count).Any(p => p.Type.Name.EndsWith("Options", StringComparison.Ordinal)))
                {
                    Add(invocation, invocation.WithExpression(access.WithName(IdentifierName(opposite.Other))), opposite.Descriptor);
                }

                if (s_actions.Contains(name) && method.ReturnType is INamedTypeSymbol { Name: "Task", IsGenericType: false }
                    && invocation.Parent is not (ExpressionStatementSyntax or AwaitExpressionSyntax { Parent: ExpressionStatementSyntax }))
                {
                    Add(invocation, BlazorTypes.CompletedTask, s_skip);
                }

                break;
        }

        void Add(ExpressionSyntax original, ExpressionSyntax replacement, MutatorDescriptor descriptor) =>
            output.Add(new(original, replacement.WithoutTrivia(), descriptor.Id, descriptor.Description));
    }

    private static bool IsPlaywright(INamedTypeSymbol? type, string? name = null) =>
        type is not null && (name is null || type.Name == name) && type.ContainingNamespace.ToDisplayString() == Namespace;
}
