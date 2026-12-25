using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using MutateNet.Core;
using MutateNet.CSharp.Razor;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace MutateNet.CSharp.Mutators.RazorPages;

/// <summary>
/// Mutates what a <c>.cshtml</c> file (a Razor Page, an MVC view, a layout or a partial view) renders, through the statements
/// Razor generates for it: output, attributes, tag helpers, partial views and sections.
/// </summary>
internal sealed class ViewMutator : IRazorMutator
{
    private static readonly MutatorDescriptor s_output = new("razorpages.remove-output", "razorpages", "do not render @expression");
    private static readonly MutatorDescriptor s_encodeRaw = new("razorpages.encode-raw", "razorpages", "@Html.Raw(x) → @x, which encodes the HTML in x");
    private static readonly MutatorDescriptor s_attribute = new("razorpages.remove-attribute", "razorpages", "remove an HTML attribute whose value has C# in it");
    private static readonly MutatorDescriptor s_partial = new("razorpages.remove-partial", "razorpages", "do not render a partial view or a view component");
    private static readonly MutatorDescriptor s_section = new("razorpages.remove-section", "razorpages", "do not define @section Name { ... }");
    private static readonly MutatorDescriptor s_tagHelper = new("razorpages.skip-tag-helper", "razorpages", "render an element without its tag helper: <input asp-for=\"Name\"> → <input>");
    private static readonly MutatorDescriptor s_tagHelperAttribute = new("razorpages.remove-tag-helper-attribute", "razorpages", "do not pass an attribute to a tag helper: asp-route-id=\"@Model.Id\"");
    private static readonly MutatorDescriptor s_text = new("razorpages.remove-text", "razorpages", "remove static text") { Profile = MutatorProfile.Strong };
    private static readonly MutatorDescriptor s_staticAttribute = new("razorpages.remove-static-attribute", "razorpages", "remove a plain HTML attribute: class=\"total\"") { Profile = MutatorProfile.Strong };
    private static readonly MutatorDescriptor s_unencoded = new("razorpages.skip-encoding", "razorpages", "@text → @Html.Raw(text), which lets HTML in the text through") { Profile = MutatorProfile.Strong };

    public IReadOnlyList<MutatorDescriptor> Descriptors { get; } =
        [s_output, s_encodeRaw, s_attribute, s_partial, s_section, s_tagHelper, s_tagHelperAttribute, s_text, s_staticAttribute, s_unencoded];

    public IReadOnlyList<SyntaxKind> Kinds { get; } = [SyntaxKind.ExpressionStatement];

    /// <summary>Does nothing: without the <c>.cshtml</c> file there is no markup to mutate.</summary>
    public void Mutate(SyntaxNode node, SemanticModel model, List<MutationCandidate> output, CancellationToken cancellationToken)
    {
    }

    public void Mutate(SyntaxNode node, RazorDocument razor, SemanticModel model, List<(MutationCandidate Candidate, TextSpan Span)> output, CancellationToken cancellationToken)
    {
        var statement = (ExpressionStatementSyntax)node;
        foreach (ViewPart part in razor.Views(statement))
        {
            string text = razor.Text.ToString(part.Span);
            (MutatorDescriptor descriptor, string shown) = part.Kind switch
            {
                ViewPartKind.Output => (s_output, "@* removed *@"),
                ViewPartKind.Partial => (s_partial, "@* removed *@"),
                ViewPartKind.Section => (s_section, "@* removed *@"),
                ViewPartKind.DynamicAttribute => (s_attribute, "@* removed *@"),
                ViewPartKind.StaticAttribute => (s_staticAttribute, "@* removed *@"),
                ViewPartKind.TagHelper => (s_tagHelper, $"@* {text} without its tag helper *@"),
                ViewPartKind.TagHelperAttribute => (s_tagHelperAttribute, "@* removed *@"),
                _ => (s_text, "@* removed *@"),
            };
            Add(part, descriptor, part.Rest ?? Block(), shown);
            if (part.Kind == ViewPartKind.Output)
            {
                MutateEncoding(part);
            }
        }

        void Add(ViewPart part, MutatorDescriptor descriptor, StatementSyntax rest, string shown) =>
            output.Add((new(part.Statements[0], rest, descriptor.Id, descriptor.Description) { Shown = shown, AlsoRemoved = [.. part.Statements.Skip(1)] }, part.Span));

        void MutateEncoding(ViewPart part)
        {
            var write = (InvocationExpressionSyntax)statement.Expression;
            ExpressionSyntax value = write.ArgumentList.Arguments[0].Expression;
            if (value is InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Expression: IdentifierNameSyntax { Identifier.ValueText: "Html" }, Name.Identifier.ValueText: "Raw" }, ArgumentList.Arguments: [{ Expression: var raw }] })
            {
                Add(part, s_encodeRaw, statement.ReplaceNode(value, raw.WithoutTrivia()).WithoutTrivia(), $"@({raw.WithoutTrivia()})");
            }
            else if (value is not LiteralExpressionSyntax && model.GetTypeInfo(value, cancellationToken).Type?.SpecialType == SpecialType.System_String)
            {
                // Only text that can hold HTML: a number is the same either way.
                Add(part, s_unencoded, statement.WithExpression(write.WithExpression(IdentifierName("WriteLiteral"))).WithoutTrivia(), $"@Html.Raw({value.WithoutTrivia()})");
            }
        }
    }
}
