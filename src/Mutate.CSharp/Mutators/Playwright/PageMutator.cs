using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using MutateNet.Core;
using MutateNet.CSharp.Razor;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace MutateNet.CSharp.Mutators.Playwright;

/// <summary>
/// Mutates what a <c>.razor</c> file shows in a way that only a browser notices, for projects with Playwright tests. The element
/// is still in the page, so a component test finds it, but a person cannot see it, click it, follow it or be told what it is.
/// </summary>
internal sealed partial class PageMutator : IRazorMutator
{
    private static readonly MutatorDescriptor s_hide = PlaywrightMutators.Descriptor("page.hide-element", "an element is in the page but not visible");
    private static readonly MutatorDescriptor s_disable = PlaywrightMutators.Descriptor("page.disable-control", "a button or input is disabled");
    private static readonly MutatorDescriptor s_role = PlaywrightMutators.Descriptor("page.lose-role", "a button or heading only looks like one: <button> → <span>, <h1> → <div>");
    private static readonly MutatorDescriptor s_label = PlaywrightMutators.Descriptor("page.change-label", "change an attribute that names an element: aria-label, role, data-testid, placeholder, alt, title, for");
    private static readonly MutatorDescriptor s_link = PlaywrightMutators.Descriptor("page.break-link", "a link leads nowhere: href=\"/functions\"");

    private const string Nowhere = "javascript:void(0)";
    private const string OtherLabel = "mutated";
    private const string Hidden = "display:none!important";

    // What people read or use. A box around it (div, section, ul) would only ask the same question again.
    private static readonly HashSet<string> s_visible = new(StringComparer.OrdinalIgnoreCase)
    {
        "a", "button", "dialog", "h1", "h2", "h3", "h4", "h5", "h6", "img", "input", "label", "li", "output", "p", "select", "summary", "td", "textarea", "th",
    };

    private static readonly HashSet<string> s_controls = new(StringComparer.OrdinalIgnoreCase) { "button", "input", "select", "textarea" };

    private static readonly HashSet<string> s_labels = new(StringComparer.OrdinalIgnoreCase)
    {
        "alt", "aria-label", "aria-labelledby", "data-testid", "for", "placeholder", "role", "title",
    };

    public IReadOnlyList<MutatorDescriptor> Descriptors { get; } = [s_hide, s_disable, s_role, s_label, s_link];

    public IReadOnlyList<SyntaxKind> Kinds { get; } = [SyntaxKind.ExpressionStatement];

    /// <summary>Does nothing: without the <c>.razor</c> file there is no markup to mutate.</summary>
    public void Mutate(SyntaxNode node, SemanticModel model, List<MutationCandidate> output, CancellationToken cancellationToken)
    {
    }

    public void Mutate(SyntaxNode node, RazorDocument razor, SemanticModel model, List<(MutationCandidate Candidate, TextSpan Span)> output, CancellationToken cancellationToken)
    {
        if (node is not ExpressionStatementSyntax { Expression: InvocationExpressionSyntax invocation } statement)
        {
            return;
        }

        RenderCall call = razor.Call(invocation);
        switch (call.Kind)
        {
            case RenderCallKind.Element when Text(invocation, 1) is { } name:
                MutateElement(statement, invocation, name, call.Span, output);
                break;

            case RenderCallKind.StaticAttribute when Text(invocation, 1) is { } attribute && Text(invocation, 2) is { } value:
                (MutatorDescriptor Descriptor, string Value)? change = s_labels.Contains(attribute) ? (s_label, OtherLabel)
                    : attribute.Equals("href", StringComparison.OrdinalIgnoreCase) && IsLink(value) && OwnerIsAnchor(statement) ? (s_link, Nowhere)
                    : null;
                if (change is { } made)
                {
                    Add(WithText(invocation, 2, made.Value), made.Descriptor, call.Span, $"{attribute}=\"{made.Value}\"");
                }

                break;

            case RenderCallKind.StaticMarkup when Text(invocation, 1) is { } markup:
                foreach (Edit edit in EditsOf(markup))
                {
                    // A place inside the markup is known only when the file has it as the generator wrote it.
                    int offset = markup.Length - markup.TrimStart().Length;
                    bool same = razor.Text.ToString(call.Span) == markup.Trim();
                    Add(
                        WithText(invocation, 1, edit.Markup),
                        edit.Descriptor,
                        same ? new TextSpan(call.Span.Start + edit.Start - offset, edit.Length) : call.Span,
                        same ? edit.Shown : $"@* {edit.Descriptor.Description} *@");
                }

                break;
        }

        void Add(InvocationExpressionSyntax changed, MutatorDescriptor descriptor, TextSpan span, string shown) =>
            output.Add((new(statement, statement.WithExpression(changed).WithoutTrivia(), descriptor.Id, descriptor.Description) { Shown = shown }, span));
    }

    private static void MutateElement(ExpressionStatementSyntax open, InvocationExpressionSyntax invocation, string name, TextSpan span, List<(MutationCandidate Candidate, TextSpan Span)> output)
    {
        // A splatted @attributes can hold any name; the last one wins in the browser, so the mutant would do nothing.
        if (AttributesAfter(open) is not { } attributes)
        {
            return;
        }

        bool isHiddenInput = name.Equals("input", StringComparison.OrdinalIgnoreCase) && attributes.GetValueOrDefault("type") == "hidden";
        if (!isHiddenInput && (s_visible.Contains(name) || attributes.Keys.Any(s_labels.Contains)))
        {
            // Inline style beats a class that sets display; the hidden attribute stands in when there is a style already.
            if (!attributes.ContainsKey("style"))
            {
                AddAttribute("style", LiteralExpression(SyntaxKind.StringLiteralExpression, Literal(Hidden)), s_hide, $"<{name} style=\"{Hidden}\"");
            }
            else if (!attributes.ContainsKey("hidden"))
            {
                AddAttribute("hidden", LiteralExpression(SyntaxKind.TrueLiteralExpression), s_hide, $"<{name} hidden");
            }
        }

        if (!isHiddenInput && s_controls.Contains(name) && !attributes.ContainsKey("disabled"))
        {
            AddAttribute("disabled", LiteralExpression(SyntaxKind.TrueLiteralExpression), s_disable, $"<{name} disabled");
        }

        if (WithoutRole(name) is { } other && !attributes.ContainsKey("role"))
        {
            Add(open.WithExpression(WithText(invocation, 1, other)).WithoutTrivia(), s_role, $"<{other}");
        }

        void AddAttribute(string attribute, ExpressionSyntax value, MutatorDescriptor descriptor, string shown)
        {
            var builder = (MemberAccessExpressionSyntax)invocation.Expression;
            InvocationExpressionSyntax added = InvocationExpression(
                MemberAccessExpression(SyntaxKind.SimpleMemberAccessExpression, builder.Expression.WithoutTrivia(), IdentifierName("AddAttribute")),
                ArgumentList(SeparatedList(
                [
                    invocation.ArgumentList.Arguments[0].WithoutTrivia(),
                    Argument(LiteralExpression(SyntaxKind.StringLiteralExpression, Literal(attribute))),
                    Argument(value),
                ])));
            Add(Block(open.WithoutTrivia(), ExpressionStatement(added)), descriptor, shown);
        }

        void Add(StatementSyntax replacement, MutatorDescriptor descriptor, string shown) =>
            output.Add((new(open, replacement, descriptor.Id, descriptor.Description) { Shown = shown }, span));
    }

    /// <summary>
    /// The attributes the statements after an opening tag give it, with the values that are plain text; null when it takes
    /// <c>@attributes</c>, whose names are not known.
    /// </summary>
    private static Dictionary<string, string?>? AttributesAfter(ExpressionStatementSyntax open)
    {
        var attributes = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (StatementSyntax next in Siblings(open).SkipWhile(s => s != open).Skip(1))
        {
            if (next is not ExpressionStatementSyntax { Expression: InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Name.Identifier.ValueText: var method } } call })
            {
                break;
            }

            if (method == "AddMultipleAttributes")
            {
                return null;
            }

            if (method == "AddAttribute")
            {
                if (Text(call, 1) is { } attribute)
                {
                    attributes[attribute] = Text(call, 2);
                }
            }
            else if (method is not ("SetKey" or "SetUpdatesAttributeName" or "AddEventPreventDefaultAttribute" or "AddEventStopPropagationAttribute"))
            {
                break;
            }
        }

        return attributes;
    }

    /// <summary>True when the attribute that <paramref name="attribute"/> adds belongs to an <c>a</c>.</summary>
    private static bool OwnerIsAnchor(ExpressionStatementSyntax attribute) =>
        Siblings(attribute).TakeWhile(s => s != attribute).OfType<ExpressionStatementSyntax>()
            .Select(s => s.Expression).OfType<InvocationExpressionSyntax>()
            .LastOrDefault(i => i.Expression is MemberAccessExpressionSyntax { Name.Identifier.ValueText: "OpenElement" }) is { } open
        && "a".Equals(Text(open, 1), StringComparison.OrdinalIgnoreCase);

    private static SyntaxList<StatementSyntax> Siblings(StatementSyntax statement) => statement.Parent switch
    {
        BlockSyntax block => block.Statements,
        SwitchSectionSyntax section => section.Statements,
        _ => SingletonList(statement),
    };

    private static string? WithoutRole(string name) => name.ToLowerInvariant() switch
    {
        "button" => "span",
        "h1" or "h2" or "h3" or "h4" or "h5" or "h6" => "div",
        _ => null,
    };

    private static bool IsLink(string href) => href.Length > 0 && href[0] != '#';

    private static string? Text(InvocationExpressionSyntax invocation, int argument) =>
        invocation.ArgumentList.Arguments.Count > argument && invocation.ArgumentList.Arguments[argument].Expression is LiteralExpressionSyntax { RawKind: (int)SyntaxKind.StringLiteralExpression } literal
            ? literal.Token.ValueText
            : null;

    private static InvocationExpressionSyntax WithText(InvocationExpressionSyntax invocation, int argument, string text)
    {
        ExpressionSyntax old = invocation.ArgumentList.Arguments[argument].Expression;
        return invocation.ReplaceNode(old, LiteralExpression(SyntaxKind.StringLiteralExpression, Literal(text)));
    }

    /// <summary>One change to markup without C#: what it becomes, and the part of it that changes.</summary>
    internal readonly record struct Edit(MutatorDescriptor Descriptor, int Start, int Length, string Shown, string Markup);

    /// <summary>
    /// The changes to a piece of markup that Razor writes as one string, because it has no C# in it. It is hidden as a whole:
    /// its elements appear and disappear together.
    /// </summary>
    internal static IEnumerable<Edit> EditsOf(string markup)
    {
        // A comment or script can hold what looks like a tag; blanked, the positions stay right.
        string readable = NotMarkup().Replace(markup, m => new string(' ', m.Length));
        Match[] tags = [.. OpeningTag().Matches(readable).Cast<Match>()];
        if (tags.FirstOrDefault(t => s_visible.Contains(t.Groups["name"].Value) && !HiddenInput().IsMatch(t.Value)) is { } visible)
        {
            yield return new(s_hide, visible.Index, visible.Length, $"@* hidden: {visible.Value} *@", $"<div style=\"{Hidden}\">{markup}</div>");
        }

        foreach (Match tag in tags)
        {
            Group name = tag.Groups["name"];
            Match[] attributes = [.. PlainAttribute().Matches(tag.Value).Cast<Match>()];
            bool Has(string attribute) => attributes.Any(a => a.Groups["name"].Value.Equals(attribute, StringComparison.OrdinalIgnoreCase));

            if (s_controls.Contains(name.Value) && !Has("disabled") && !HiddenInput().IsMatch(tag.Value))
            {
                yield return Replace(s_disable, tag.Index, 1 + name.Length, $"<{name.Value} disabled");
            }

            if (WithoutRole(name.Value) is { } other && !Has("role") && readable.IndexOf($"</{name.Value}>", tag.Index, StringComparison.Ordinal) is > 0 and int close)
            {
                string changed = markup[..tag.Index] + "<" + other + markup[(tag.Index + 1 + name.Length)..close] + $"</{other}>" + markup[(close + name.Length + 3)..];
                yield return new(s_role, tag.Index, 1 + name.Length, "<" + other, changed);
            }

            foreach (Match attribute in attributes.Where(a => a.Groups["value"].Success))
            {
                string key = attribute.Groups["name"].Value;
                string value = attribute.Groups["value"].Value.Trim('"', '\'');
                string? to = s_labels.Contains(key) ? OtherLabel
                    : key.Equals("href", StringComparison.OrdinalIgnoreCase) && name.Value.Equals("a", StringComparison.OrdinalIgnoreCase) && IsLink(value) ? Nowhere
                    : null;
                if (to is not null)
                {
                    yield return Replace(to == Nowhere ? s_link : s_label, tag.Index + attribute.Index, attribute.Length, $"{key}=\"{to}\"");
                }
            }
        }

        Edit Replace(MutatorDescriptor descriptor, int start, int length, string text) =>
            new(descriptor, start, length, text, markup[..start] + text + markup[(start + length)..]);
    }

    [GeneratedRegex(@"<!--[\s\S]*?-->|(?<=<(?<tag>script|style)\b[^>]*>)[\s\S]*?(?=</\k<tag>>)", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex NotMarkup();

    [GeneratedRegex("""<(?<name>[A-Za-z][\w-]*)(?:[^<>"']|"[^"]*"|'[^']*')*>""", RegexOptions.CultureInvariant)]
    private static partial Regex OpeningTag();

    [GeneratedRegex("""(?<=\s)(?<name>[\w:-]+)(?:=(?<value>"[^"]*"|'[^']*'|[^\s"'>]+))?(?=[\s/>])""", RegexOptions.CultureInvariant)]
    private static partial Regex PlainAttribute();

    [GeneratedRegex("""^<input\b.*\stype=["']?hidden\b""", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex HiddenInput();
}
