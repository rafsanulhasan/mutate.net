using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using MutateNet.Core;
using MutateNet.CSharp.Mutators.Playwright;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace MutateNet.CSharp.Mutators.RazorPages;

/// <summary>
/// Mutates how the handlers of a Razor Page (<c>OnGet</c>, <c>OnPostAsync</c>) answer: a redirect after a post, showing the
/// page again when its form is not valid, an error, and the route values of a redirect.
/// </summary>
internal sealed class PageHandlerMutator : IMutator
{
    private static readonly MutatorDescriptor s_skipRedirect = new("razorpages.skip-redirect", "razorpages", "RedirectToPage(\"Index\") → Page(): no redirect after a post");
    private static readonly MutatorDescriptor s_redirect = new("razorpages.redirect-instead-of-page", "razorpages", "Page() → RedirectToPage(): the form's values and errors are lost");
    private static readonly MutatorDescriptor s_hideError = new("razorpages.page-instead-of-error", "razorpages", "NotFound(), Forbid(), BadRequest() → Page()");
    private static readonly MutatorDescriptor s_routeValues = new("razorpages.remove-route-values", "razorpages", "RedirectToPage(\"Edit\", new { id }) → RedirectToPage(\"Edit\")");

    // Cast to what all results derive from: the two sides of the switch then have one type.
    private static readonly ExpressionSyntax s_page = ParseExpression("(global::Microsoft.AspNetCore.Mvc.ActionResult)Page()");
    private static readonly ExpressionSyntax s_redirectToPage = ParseExpression("(global::Microsoft.AspNetCore.Mvc.ActionResult)RedirectToPage()");
    private static readonly ExpressionSyntax s_noValues = ParseExpression("(object)null!");

    public IReadOnlyList<MutatorDescriptor> Descriptors { get; } = [s_skipRedirect, s_redirect, s_hideError, s_routeValues];

    public IReadOnlyList<SyntaxKind> Kinds { get; } = [SyntaxKind.InvocationExpression];

    public void Mutate(SyntaxNode node, SemanticModel model, List<MutationCandidate> output, CancellationToken cancellationToken)
    {
        var invocation = (InvocationExpressionSyntax)node;
        SimpleNameSyntax? name = invocation.Expression switch
        {
            SimpleNameSyntax simple => simple,
            MemberAccessExpressionSyntax { Expression: ThisExpressionSyntax or BaseExpressionSyntax, Name: var member } => member,
            _ => null,
        };
        (MutatorDescriptor Descriptor, ExpressionSyntax Answer)? change = name?.Identifier.ValueText switch
        {
            "Page" => (s_redirect, s_redirectToPage),
            "BadRequest" or "Challenge" or "Forbid" or "NotFound" or "StatusCode" or "Unauthorized" => (s_hideError, s_page),
            { } called when called.StartsWith("RedirectTo", StringComparison.Ordinal) || called is "Redirect" or "LocalRedirect" => (s_skipRedirect, s_page),
            _ => null,
        };
        if (change is not { } made || model.GetSymbolInfo(invocation, cancellationToken).Symbol is not IMethodSymbol method || !IsPage(method.ContainingType))
        {
            return;
        }

        if (ServerMutator.AnswersWithAnyResult(invocation, model, cancellationToken))
        {
            output.Add(new(invocation, made.Answer, made.Descriptor.Id, made.Descriptor.Description) { Shown = ((CastExpressionSyntax)made.Answer).Expression.ToString() });
        }

        if (made.Descriptor == s_skipRedirect && RouteValues(invocation, method) is { } values)
        {
            output.Add(new(values, s_noValues, s_routeValues.Id, s_routeValues.Description));
        }
    }

    private static ExpressionSyntax? RouteValues(InvocationExpressionSyntax invocation, IMethodSymbol method)
    {
        for (int i = 0; i < invocation.ArgumentList.Arguments.Count; i++)
        {
            ArgumentSyntax argument = invocation.ArgumentList.Arguments[i];
            string parameter = argument.NameColon?.Name.Identifier.ValueText ?? method.Parameters[i].Name;
            if (parameter == "routeValues")
            {
                return argument.Expression is LiteralExpressionSyntax ? null : argument.Expression;
            }
        }

        return null;
    }

    private static bool IsPage(INamedTypeSymbol type) =>
        type.Name is "PageModel" or "PageBase" && type.ContainingNamespace.ToDisplayString() == "Microsoft.AspNetCore.Mvc.RazorPages";
}
