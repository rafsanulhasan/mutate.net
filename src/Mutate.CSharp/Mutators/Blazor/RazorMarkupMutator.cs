using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using MutateNet.Core;
using MutateNet.CSharp.Razor;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace MutateNet.CSharp.Mutators.Blazor;

/// <summary>
/// Mutates what a <c>.razor</c> file renders, through the render tree calls Razor generates for it: event handlers,
/// bindings, component parameters, child content, output and attributes. It runs only on Razor's output; a component
/// that builds its render tree by hand is ordinary C# to the other mutators.
/// </summary>
internal sealed class RazorMarkupMutator : IRazorMutator
{
    private static readonly MutatorDescriptor s_handler = new("blazor.remove-event-handler", "blazor", "remove an event handler: @onclick=\"Save\"");
    private static readonly MutatorDescriptor s_modifier = new("blazor.remove-event-modifier", "blazor", "remove @onclick:preventDefault or @onclick:stopPropagation");
    private static readonly MutatorDescriptor s_oneWay = new("blazor.bind-one-way", "blazor", "@bind keeps showing the value but no longer writes it back");
    private static readonly MutatorDescriptor s_bindAfter = new("blazor.skip-bind-after", "blazor", "do not call the @bind:after callback");
    private static readonly MutatorDescriptor s_parameter = new("blazor.remove-parameter", "blazor", "do not pass a parameter to a component, so its default applies");
    private static readonly MutatorDescriptor s_childContent = new("blazor.remove-child-content", "blazor", "do not pass child content (a RenderFragment) to a component");
    private static readonly MutatorDescriptor s_reference = new("blazor.remove-ref", "blazor", "do not set the @ref field");
    private static readonly MutatorDescriptor s_output = new("blazor.remove-output", "blazor", "do not render @expression");
    private static readonly MutatorDescriptor s_attribute = new("blazor.remove-attribute", "blazor", "remove an attribute whose value is C#, or @attributes");
    private static readonly MutatorDescriptor s_static = new("blazor.remove-markup", "blazor", "remove static text or elements") { Profile = MutatorProfile.Strong };
    private static readonly MutatorDescriptor s_staticAttribute = new("blazor.remove-static-attribute", "blazor", "remove a plain HTML attribute: class=\"total\"") { Profile = MutatorProfile.Strong };
    private static readonly MutatorDescriptor s_key = new("blazor.remove-key", "blazor", "remove @key") { Profile = MutatorProfile.Strong };
    private static readonly MutatorDescriptor s_renderMode = new("blazor.remove-render-mode", "blazor", "remove @rendermode") { Profile = MutatorProfile.Strong };

    public IReadOnlyList<MutatorDescriptor> Descriptors { get; } =
        [
            s_handler, s_modifier, s_oneWay, s_bindAfter, s_parameter, s_childContent, s_reference, s_output, s_attribute,
            s_static, s_staticAttribute, s_key, s_renderMode,
        ];

    public IReadOnlyList<SyntaxKind> Kinds { get; } =
        [SyntaxKind.ExpressionStatement, SyntaxKind.SimpleAssignmentExpression, SyntaxKind.InvocationExpression];

    /// <summary>Does nothing: without the <c>.razor</c> file there is no markup to mutate.</summary>
    public void Mutate(SyntaxNode node, SemanticModel model, List<MutationCandidate> output, CancellationToken cancellationToken)
    {
    }

    public void Mutate(SyntaxNode node, RazorDocument razor, SemanticModel model, List<(MutationCandidate Candidate, TextSpan Span)> output, CancellationToken cancellationToken)
    {
        switch (node)
        {
            case ExpressionStatementSyntax { Expression: InvocationExpressionSyntax invocation }:
                RenderCall call = razor.Call(invocation);
                if (Remover(call.Kind) is { } descriptor)
                {
                    // Without the value that @bind shows, what is typed is still written back.
                    string text = razor.Text.ToString(call.Span);
                    string? shown = call.Kind == RenderCallKind.DynamicAttribute && text.StartsWith("@bind", StringComparison.Ordinal) ? $"@* {text} without showing the value *@" : null;
                    output.Add((new(node, Block(), descriptor.Id, descriptor.Description) { Shown = shown }, call.Span));
                }

                break;

            // The setter @bind generates, "__value => Value = __value": the target gets its own value again. The handler
            // stays, so a test that raises the event still finds one.
            case AssignmentExpressionSyntax { Right: IdentifierNameSyntax { Identifier.ValueText: "__value" } value } assignment
                when razor.EnclosingCall(node) is { Kind: RenderCallKind.BindHandler } bind:
                output.Add((new(value, assignment.Left.WithoutTrivia(), s_oneWay.Id, s_oneWay.Description), bind.Span));
                break;

            case InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Name.Identifier.ValueText: "InvokeAsynchronousDelegate" }, ArgumentList.Arguments: [var callback] }
                when razor.Map(callback.Expression) is { } span:
                output.Add((new(node, BlazorTypes.CompletedTask, s_bindAfter.Id, s_bindAfter.Description), span));
                break;
        }
    }

    private static MutatorDescriptor? Remover(RenderCallKind kind) => kind switch
    {
        RenderCallKind.EventHandler => s_handler,
        RenderCallKind.EventModifier => s_modifier,
        RenderCallKind.DynamicAttribute => s_attribute,
        RenderCallKind.StaticAttribute => s_staticAttribute,
        RenderCallKind.Parameter => s_parameter,
        RenderCallKind.ChildContent => s_childContent,
        RenderCallKind.Output => s_output,
        RenderCallKind.StaticMarkup => s_static,
        RenderCallKind.Key => s_key,
        RenderCallKind.Reference => s_reference,
        RenderCallKind.RenderMode => s_renderMode,
        _ => null, // a bind handler is not removed (bind-one-way changes it), and the rest is plumbing or a tag
    };
}
