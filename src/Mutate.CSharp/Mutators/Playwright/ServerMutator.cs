using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using MutateNet.Core;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace MutateNet.CSharp.Mutators.Playwright;

/// <summary>
/// Mutates what an ASP.NET Core app answers a browser, for projects with Playwright tests: a page that fails, an error that
/// looks like success, a redirect to the home page, and an endpoint that no longer asks to sign in.
/// </summary>
internal sealed class ServerMutator : IMutator
{
    private static readonly MutatorDescriptor s_fail = PlaywrightMutators.Descriptor("server.fail-response", "a successful answer becomes status 500: Results.Ok(x), View(), Page()");
    private static readonly MutatorDescriptor s_hide = PlaywrightMutators.Descriptor("server.hide-error", "an error answer becomes an empty 200: Results.NotFound(), BadRequest(), Forbid()");
    private static readonly MutatorDescriptor s_home = PlaywrightMutators.Descriptor("server.redirect-home", "NavigateTo(target) → NavigateTo(\"/\"), Redirect(target) → Redirect(\"/\")");
    private static readonly MutatorDescriptor s_anonymous = PlaywrightMutators.Descriptor("server.allow-anonymous", "endpoint.RequireAuthorization() → endpoint");

    private static readonly HashSet<string> s_successes = new(StringComparer.Ordinal)
    {
        "Accepted", "Content", "Created", "File", "Json", "NoContent", "Ok", "Page", "PartialView", "Stream", "Text", "View",
    };

    private static readonly HashSet<string> s_errors = new(StringComparer.Ordinal)
    {
        "BadRequest", "Conflict", "Forbid", "InternalServerError", "NotFound", "Problem", "Unauthorized", "UnprocessableEntity", "ValidationProblem",
    };

    private static readonly ExpressionSyntax s_resultFailure = ParseExpression("global::Microsoft.AspNetCore.Http.Results.StatusCode(500)");
    private static readonly ExpressionSyntax s_resultSuccess = ParseExpression("global::Microsoft.AspNetCore.Http.Results.Ok()");

    // Cast to what all of MVC's results derive from: the two sides of the switch then have one type.
    private static readonly ExpressionSyntax s_actionFailure = ParseExpression("(global::Microsoft.AspNetCore.Mvc.ActionResult)new global::Microsoft.AspNetCore.Mvc.StatusCodeResult(500)");
    private static readonly ExpressionSyntax s_actionSuccess = ParseExpression("(global::Microsoft.AspNetCore.Mvc.ActionResult)new global::Microsoft.AspNetCore.Mvc.StatusCodeResult(200)");

    public IReadOnlyList<MutatorDescriptor> Descriptors { get; } = [s_fail, s_hide, s_home, s_anonymous];

    public IReadOnlyList<SyntaxKind> Kinds { get; } = [SyntaxKind.InvocationExpression];

    public void Mutate(SyntaxNode node, SemanticModel model, List<MutationCandidate> output, CancellationToken cancellationToken)
    {
        var invocation = (InvocationExpressionSyntax)node;
        string? name = invocation.Expression switch
        {
            MemberAccessExpressionSyntax access => access.Name.Identifier.ValueText,
            SimpleNameSyntax simple => simple.Identifier.ValueText,
            _ => null,
        };
        bool isSuccess = name is not null && s_successes.Contains(name);
        bool isError = name is not null && s_errors.Contains(name);
        if ((!isSuccess && !isError && name is not ("NavigateTo" or "Redirect" or "LocalRedirect" or "RequireAuthorization"))
            || model.GetSymbolInfo(invocation, cancellationToken).Symbol is not IMethodSymbol method)
        {
            return;
        }

        switch (name)
        {
            case "RequireAuthorization":
                // group.RequireAuthorization(); on its own is removed by statement.remove-expression.
                if (IsType(method.ContainingType, "Microsoft.AspNetCore.Builder", "AuthorizationEndpointConventionBuilderExtensions")
                    && invocation.Expression is MemberAccessExpressionSyntax { Expression: var endpoint }
                    && (invocation.Parent is not ExpressionStatementSyntax || endpoint is InvocationExpressionSyntax))
                {
                    output.Add(new(invocation, endpoint.WithoutTrivia(), s_anonymous.Id, s_anonymous.Description));
                }

                break;

            case "NavigateTo" or "Redirect" or "LocalRedirect":
                // A literal is emptied by string.to-empty, which leads home as well.
                if (invocation.ArgumentList.Arguments is [{ NameColon: null, Expression: not (LiteralExpressionSyntax or InterpolatedStringExpressionSyntax) and var target }, ..]
                    && method.Parameters is [{ Type.SpecialType: SpecialType.System_String }, ..]
                    && IsRedirect(method.ContainingType))
                {
                    output.Add(new(target, LiteralExpression(SyntaxKind.StringLiteralExpression, Literal("/")), s_home.Id, s_home.Description));
                }

                break;

            default:
                MutatorDescriptor descriptor = isSuccess ? s_fail : s_hide;
                if (IsType(method.ContainingType, "Microsoft.AspNetCore.Http", "Results"))
                {
                    output.Add(new(invocation, isSuccess ? s_resultFailure : s_resultSuccess, descriptor.Id, descriptor.Description));
                }
                else if (IsMvc(method.ContainingType) && AnswersWithAnyResult(invocation, model, cancellationToken))
                {
                    output.Add(new(invocation, isSuccess ? s_actionFailure : s_actionSuccess, descriptor.Id, descriptor.Description));
                }

                break;
        }
    }

    private static bool IsRedirect(INamedTypeSymbol type) =>
        IsMvc(type)
        || IsType(type, "Microsoft.AspNetCore.Http", "Results")
        || IsType(type, "Microsoft.AspNetCore.Http", "HttpResponse")
        || IsType(type, "Microsoft.AspNetCore.Components", "NavigationManager");

    private static bool IsMvc(INamedTypeSymbol type) =>
        IsType(type, "Microsoft.AspNetCore.Mvc", "ControllerBase")
        || IsType(type, "Microsoft.AspNetCore.Mvc", "Controller")
        || IsType(type, "Microsoft.AspNetCore.Mvc.RazorPages", "PageModel")
        || IsType(type, "Microsoft.AspNetCore.Mvc.RazorPages", "PageBase");

    private static bool IsType(INamedTypeSymbol type, string @namespace, string name) =>
        type.Name == name && type.ContainingNamespace.ToDisplayString() == @namespace;

    /// <summary>
    /// True when the expression is what a member returns, on its own or as a branch of <c>?:</c>, <c>??</c> or a switch
    /// expression, and that member may return any result (<c>IActionResult</c>, <c>ActionResult</c>, <c>ActionResult&lt;T&gt;</c>).
    /// </summary>
    internal static bool AnswersWithAnyResult(ExpressionSyntax expression, SemanticModel model, CancellationToken cancellationToken)
    {
        SyntaxNode value = expression;
        while (value.Parent is ParenthesizedExpressionSyntax or SwitchExpressionArmSyntax
            || (value.Parent is ConditionalExpressionSyntax conditional && conditional.Condition != value)
            || (value.Parent is SwitchExpressionSyntax && value is SwitchExpressionArmSyntax)
            || value.Parent is BinaryExpressionSyntax { RawKind: (int)SyntaxKind.CoalesceExpression })
        {
            value = value.Parent;
        }

        if (value.Parent is null || Property.PropertyMutator.Returned(value.Parent, model, cancellationToken) is not { } returned)
        {
            return false;
        }

        ITypeSymbol type = returned.Method.ReturnType;
        if (type is INamedTypeSymbol { Name: "Task" or "ValueTask", TypeArguments: [var result] })
        {
            type = result;
        }

        return type.Name is "IActionResult" or "ActionResult" && type.ContainingNamespace.ToDisplayString() == "Microsoft.AspNetCore.Mvc";
    }
}

/// <summary>What the mutators for projects with Playwright tests share.</summary>
internal static class PlaywrightMutators
{
    /// <summary>A descriptor that no profile turns on: <see cref="TestLibraryMutators"/> does, when it finds Playwright tests.</summary>
    public static MutatorDescriptor Descriptor(string id, string description) => new("playwright." + id, "playwright", description) { NeedsTestLibrary = true };
}
