using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace MutateNet.CSharp.Razor;

/// <summary>What a part of a <c>.cshtml</c> file is.</summary>
internal enum ViewPartKind
{
    /// <summary><c>@expression</c>.</summary>
    Output,

    /// <summary><c>&lt;partial&gt;</c>, <c>&lt;vc:name&gt;</c>, <c>@await Html.PartialAsync(...)</c> or <c>@await Component.InvokeAsync(...)</c>.</summary>
    Partial,

    /// <summary><c>@section Name { ... }</c>.</summary>
    Section,

    /// <summary>An HTML attribute whose value has C# in it.</summary>
    DynamicAttribute,

    /// <summary>An attribute written as plain HTML.</summary>
    StaticAttribute,

    /// <summary>An element that a tag helper changes: <c>&lt;input asp-for="Name"&gt;</c>.</summary>
    TagHelper,

    /// <summary>An attribute that sets a property of a tag helper.</summary>
    TagHelperAttribute,

    /// <summary>Text without any C#.</summary>
    Text,
}

/// <summary>
/// A part of a <c>.cshtml</c> file. To take it out, <see cref="Statements"/> are not run, or
/// <see cref="Rest"/> runs instead of the only one.
/// </summary>
internal sealed record ViewPart(ViewPartKind Kind, TextSpan Span, IReadOnlyList<StatementSyntax> Statements, StatementSyntax? Rest = null);

/// <summary>
/// The part that reads <c>.cshtml</c> files. Razor writes them as statements in order: <c>WriteLiteral("&lt;p&gt;")</c>,
/// <c>Write(expression)</c>, <c>BeginWriteAttribute ... EndWriteAttribute</c>, and a block of statements for an element with tag helpers.
/// </summary>
internal sealed partial class RazorDocument
{
    private const string TagHelperContext = "__tagHelperExecutionContext";

    // These run on elements that nobody marked for them, or only as a part of another one.
    private static readonly HashSet<string> s_implicitTagHelpers = new(StringComparer.Ordinal)
    {
        "BodyTagHelper", "HeadTagHelper", "OptionTagHelper", "RenderAtEndOfFormTagHelper", "UrlResolutionTagHelper",
    };

    private readonly Dictionary<StatementSyntax, List<ViewPart>> _views = [];
    private readonly Dictionary<string, string> _staticAttributes = [];
    private readonly HtmlState _html = new();
    private int _cursor;

    // The file with its Razor comments blanked, so that nothing is found in them.
    private readonly string _uncommented;

    private static bool IsView(string path) => path.EndsWith(".cshtml", StringComparison.OrdinalIgnoreCase);

    /// <summary>The parts of the <c>.cshtml</c> file that <paramref name="statement"/> is the first statement of.</summary>
    public IReadOnlyList<ViewPart> Views(StatementSyntax statement) => _views.TryGetValue(statement, out List<ViewPart>? parts) ? parts : [];

    private void ReadViews(SyntaxNode root, CancellationToken cancellationToken)
    {
        foreach (VariableDeclaratorSyntax field in root.DescendantNodes().OfType<VariableDeclaratorSyntax>())
        {
            // The attributes without C# of elements with tag helpers are in static fields.
            if (field.Identifier.ValueText.StartsWith("__tagHelperAttribute_", StringComparison.Ordinal)
                && field.Initializer?.Value is ObjectCreationExpressionSyntax { ArgumentList.Arguments: var arguments } && Literal(arguments, 0) is { } name)
            {
                _staticAttributes[field.Identifier.ValueText] = name;
            }
        }

        foreach (BlockSyntax body in root.DescendantNodes().OfType<MethodDeclarationSyntax>().Select(m => m.Body).OfType<BlockSyntax>().OrderBy(FirstMapped))
        {
            _html.Reset();
            Walk(body, cancellationToken);
        }
    }

    /// <summary>Where the first C# of the file in <paramref name="node"/> is: methods in <c>@functions</c> are written after the page's own.</summary>
    private int FirstMapped(SyntaxNode node)
    {
        if (node.Parent is MethodDeclarationSyntax { Identifier.ValueText: "ExecuteAsync" })
        {
            return -1;
        }

        return node.DescendantTokens().Select(Map).FirstOrDefault(s => s is not null)?.Start ?? int.MaxValue;
    }

    private void Walk(SyntaxNode node, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        switch (node)
        {
            case BlockSyntax block:
                ReadStatements(block.Statements, cancellationToken);
                break;

            case SwitchSectionSyntax section:
                ReadStatements(section.Statements, cancellationToken);
                break;

            case IdentifierNameSyntax or LiteralExpressionSyntax:
                Advance(Map(node));
                break;

            default:
                foreach (SyntaxNode child in node.ChildNodes())
                {
                    Walk(child, cancellationToken);
                }

                break;
        }
    }

    private void Advance(TextSpan? passed) => _cursor = Math.Max(_cursor, passed?.End ?? 0);

    private void AddView(ViewPart part)
    {
        if (!_views.TryGetValue(part.Statements[0], out List<ViewPart>? parts))
        {
            _views[part.Statements[0]] = parts = [];
        }

        parts.Add(part);
    }

    private void ReadStatements(SyntaxList<StatementSyntax> statements, CancellationToken cancellationToken)
    {
        for (int i = 0; i < statements.Count; i++)
        {
            StatementSyntax statement = statements[i];
            if (IsTagHelperScope(statement, "Begin") is { } begin)
            {
                int end = IndexOf(statements, i + 1, s => IsTagHelperScope(s, "End") is not null);
                ReadElement(begin, [.. statements.Skip(i + 1).Take(end - i - 1)], cancellationToken);
                i = end;
                continue;
            }

            InvocationExpressionSyntax? call = GeneratedCall(statement);
            SeparatedSyntaxList<ArgumentSyntax> arguments = call?.ArgumentList.Arguments ?? default;
            switch (NameOf(call))
            {
                case "WriteLiteral" when Literal(arguments, 0) is { } html:
                    ReadHtml(statement, call!, html);
                    break;

                case "Write" when arguments is [{ Expression: var value }]:
                    if (!RendersLayoutPart(value) && MappedPart(value) is { } output)
                    {
                        AddView(new(RendersView(value) ? ViewPartKind.Partial : ViewPartKind.Output, WithAt(output), [statement]));
                    }

                    Walk(value, cancellationToken);
                    break;

                case "BeginWriteAttribute":
                    int last = IndexOf(statements, i + 1, s => NameOf(GeneratedCall(s)) == "EndWriteAttribute");
                    StatementSyntax[] attribute = [.. statements.Skip(i).Take(last - i + 1)];
                    if (WrittenAttribute(arguments) is { } written)
                    {
                        AddView(new(ViewPartKind.DynamicAttribute, written, attribute));
                    }

                    foreach (StatementSyntax part in attribute)
                    {
                        Walk(part, cancellationToken);
                    }

                    Advance(WrittenAttribute(arguments));
                    i = last;
                    break;

                case "DefineSection" when Literal(arguments, 0) is { } name:
                    if (FindInView($@"@section\s+{Regex.Escape(name)}\b") is { } section)
                    {
                        AddView(new(ViewPartKind.Section, section, [statement]));
                        Advance(section);
                    }

                    _html.Reset();
                    Walk(call!, cancellationToken);
                    break;

                default:
                    Walk(statement, cancellationToken);
                    break;
            }
        }
    }

    /// <summary>
    /// Reads the statements between the begin and the end of an element with tag helpers. Its content comes first, in a
    /// lambda; then its tag helpers, their properties and the other attributes, whose C# lies before the content: it does not
    /// move the place where the search goes on.
    /// </summary>
    private void ReadElement(InvocationExpressionSyntax begin, StatementSyntax[] statements, CancellationToken cancellationToken)
    {
        string name = Literal(begin.ArgumentList.Arguments, 0) ?? "";
        TextSpan? tag = name.Length == 0 ? null : FindInView($@"<{Regex.Escape(name)}(?![\w:.-])");
        if (tag is { } opened)
        {
            _cursor = EndOfTag(opened.End);
        }

        _html.Reset();
        Walk(begin.ArgumentList, cancellationToken);
        _html.Reset();
        if (tag is { } found)
        {
            ReadTag(found, name, statements);
        }
    }

    private void ReadTag(TextSpan tag, string name, StatementSyntax[] statements)
    {
        var helpers = new List<(string Type, StatementSyntax Add)>();
        var bound = new List<BoundAttribute>();
        var pending = new List<StatementSyntax>();
        StatementSyntax? write = null;
        string? type = null;
        for (int i = 0; i < statements.Length; i++)
        {
            StatementSyntax statement = statements[i];
            if (statement is ExpressionStatementSyntax { Expression: AssignmentExpressionSyntax assignment })
            {
                if (assignment.Right is InvocationExpressionSyntax { Expression: GenericNameSyntax { Identifier.ValueText: "CreateTagHelper", TypeArgumentList.Arguments: [var helper] } })
                {
                    type = SimpleName(helper);
                }
                else if (assignment.Left is MemberAccessExpressionSyntax or ElementAccessExpressionSyntax)
                {
                    // A second tag helper takes the value from the first one, after the attribute was added.
                    BoundAttribute? shared = bound.Find(b => b.Statements.Any(s => SetsSameValue(s, assignment)));
                    (shared?.Statements ?? pending).Add(statement);
                }
            }

            if (statement is IfStatementSyntax check && check.Statement.DescendantNodes().OfType<IdentifierNameSyntax>().Any(n => n.Identifier.ValueText == "InvalidTagHelperIndexerAssignment"))
            {
                // It looks whether the dictionary for asp-route-* is there, and that alone makes an empty one, with which a form still gets an action.
                pending.Add(statement);
                continue;
            }

            if (statement is not ExpressionStatementSyntax { Expression: InvocationExpressionSyntax call })
            {
                continue;
            }

            SeparatedSyntaxList<ArgumentSyntax> arguments = call.ArgumentList.Arguments;
            switch (call.Expression)
            {
                case MemberAccessExpressionSyntax { Expression: IdentifierNameSyntax { Identifier.ValueText: TagHelperContext }, Name.Identifier.ValueText: var method }:
                    switch (method)
                    {
                        case "Add" when type is { } added:
                            helpers.Add((added, statement));
                            break;

                        case "AddTagHelperAttribute" when AttributeName(arguments) is { } property:
                            // The mutant is made at the first statement, which has to be an expression statement.
                            StatementSyntax[] settings = [.. pending.OrderBy(s => s is IfStatementSyntax), statement];
                            bound.Add(new(property, pending.OfType<ExpressionStatementSyntax>().Select(HelperSetBy).FirstOrDefault(), [.. settings]));
                            pending.Clear();
                            break;

                        case "AddHtmlAttribute" when AttributeName(arguments) is { } plain && FindAttribute(plain, tag.Start, statement) is { } span:
                            AddView(new(ViewPartKind.StaticAttribute, span, [statement]));
                            break;
                    }

                    break;

                case IdentifierNameSyntax { Identifier.ValueText: "BeginAddHtmlAttributeValues" } when Literal(arguments, 1) is { } attribute:
                    int last = IndexOf(statements, i + 1, s => NameOf(GeneratedCall(s)) == "EndAddHtmlAttributeValues");
                    StatementSyntax[] parts = statements[i..(last + 1)];
                    if (FindAttribute(attribute, tag.Start, LastMapped(parts)) is { } dynamic)
                    {
                        AddView(new(ViewPartKind.DynamicAttribute, dynamic, parts));
                    }

                    break;

                case IdentifierNameSyntax { Identifier.ValueText: "Write" }:
                    write = statement;
                    break;
            }
        }

        bool rendersView = helpers.Any(h => h.Type == "PartialTagHelper") || name.StartsWith("vc:", StringComparison.Ordinal);
        if (rendersView && write is not null)
        {
            AddView(new(ViewPartKind.Partial, tag, [write]));
        }
        else if (helpers.Any(h => !s_implicitTagHelpers.Contains(h.Type)))
        {
            AddView(new(ViewPartKind.TagHelper, tag, [.. helpers.Select(h => h.Add)]));
            if (bound.Count == 1)
            {
                return; // without its only attribute the tag helper does nothing: the same change again
            }
        }

        foreach (BoundAttribute attribute in bound.Where(CanBeLeftOut))
        {
            if (FindAttribute(attribute.Name, tag.Start, LastMapped(attribute.Statements)) is { } span)
            {
                AddView(new(ViewPartKind.TagHelperAttribute, span, attribute.Statements));
            }
        }
    }

    private sealed record BoundAttribute(string Name, string? Helper, List<StatementSyntax> Statements);

    /// <summary>False for an attribute its tag helper always fails without, and for one that says what is true without it.</summary>
    private static bool CanBeLeftOut(BoundAttribute attribute) => (attribute.Helper, attribute.Name.ToLowerInvariant()) switch
    {
        ("OptionTagHelper", _) => false,
        ("PartialTagHelper", "name") => false,
        ("FormTagHelper", "method" or "asp-antiforgery") => false,
        ("ImageTagHelper" or "LinkTagHelper" or "ScriptTagHelper", "src" or "href") => false,
        _ => !attribute.Statements.Any(s => s.DescendantNodes().OfType<IdentifierNameSyntax>().Any(n => n.Identifier.ValueText == "CreateModelExpression")),
    };

    /// <summary>The type of the tag helper an assignment such as <c>__Microsoft_AspNetCore_Mvc_TagHelpers_FormTagHelper.Method = ...</c> sets a property of.</summary>
    private static string HelperSetBy(StatementSyntax assignment)
    {
        string field = assignment.GetFirstToken().ValueText;
        return field[(field.LastIndexOf('_') + 1)..];
    }

    /// <summary>True when <paramref name="next"/> takes its value from what <paramref name="earlier"/> set, or from the same static attribute.</summary>
    private static bool SetsSameValue(StatementSyntax earlier, AssignmentExpressionSyntax next)
    {
        if (earlier is not ExpressionStatementSyntax { Expression: AssignmentExpressionSyntax set })
        {
            return false;
        }

        return AreEquivalent(next.Right, set.Left)
            || (next.Right is CastExpressionSyntax && AreEquivalent(next.Right, set.Right));
    }

    private string? AttributeName(SeparatedSyntaxList<ArgumentSyntax> arguments) =>
        Literal(arguments, 0) ?? (arguments is [{ Expression: IdentifierNameSyntax field }, ..] ? _staticAttributes.GetValueOrDefault(field.Identifier.ValueText) : null);

    private StatementSyntax? LastMapped(IEnumerable<StatementSyntax> statements) => statements.LastOrDefault(s => MappedPart(s) is not null);

    /// <summary>The attribute that <c>BeginWriteAttribute</c> starts: the generator passes its place in the file.</summary>
    private TextSpan? WrittenAttribute(SeparatedSyntaxList<ArgumentSyntax> arguments)
    {
        if (Literal(arguments, 1) is not { } prefix || Literal(arguments, 3) is not { } suffix || Number(arguments, 2) is not { } start || Number(arguments, 4) is not { } end
            || start < 0 || end < start || end + suffix.Length > Source.Length
            || string.CompareOrdinal(Source, start, prefix, 0, prefix.Length) != 0 || string.CompareOrdinal(Source, end, suffix, 0, suffix.Length) != 0)
        {
            return null;
        }

        return TextSpan.FromBounds(start + prefix.Length - prefix.TrimStart().Length, end + suffix.Length);
    }

    private static int? Number(SeparatedSyntaxList<ArgumentSyntax> arguments, int index) =>
        arguments.Count > index && arguments[index].Expression is LiteralExpressionSyntax { Token.Value: int value } ? value : null;

    /// <summary>Finds the text and the plain attributes in a piece of HTML the generator copied from the file.</summary>
    private void ReadHtml(StatementSyntax statement, InvocationExpressionSyntax call, string html)
    {
        int at = _uncommented.IndexOf(html, _cursor, StringComparison.Ordinal);
        if (at < 0)
        {
            _html.Read(html); // written another way (@@ is one @ there): only what it opens or closes counts
            return;
        }

        _cursor = at + html.Length;
        ExpressionSyntax literal = call.ArgumentList.Arguments[0].Expression;
        foreach ((bool isText, int start, int length) in _html.Read(html))
        {
            // An attribute goes with the space before it.
            int from = isText ? start : start - 1;
            string rest = html[..from] + html[(start + length)..];
            StatementSyntax changed = statement.ReplaceNode(literal, LiteralExpression(SyntaxKind.StringLiteralExpression, SyntaxFactory.Literal(rest))).WithoutTrivia();
            AddView(new(isText ? ViewPartKind.Text : ViewPartKind.StaticAttribute, new TextSpan(at + start, length), [statement], changed));
        }
    }

    /// <summary>The end of the opening tag whose name ends at <paramref name="position"/>.</summary>
    private int EndOfTag(int position)
    {
        char quote = '\0';
        for (int i = position; i < Source.Length; i++)
        {
            char c = Source[i];
            if (quote != '\0')
            {
                quote = c == quote ? '\0' : quote;
            }
            else if (c is '"' or '\'')
            {
                quote = c;
            }
            else if (c == '>')
            {
                return i + 1;
            }
        }

        return position;
    }

    private TextSpan? FindInView(string pattern)
    {
        Match match = new Regex(pattern, RegexOptions.CultureInvariant).Match(_uncommented, Math.Min(_cursor, _uncommented.Length));
        return match.Success ? new TextSpan(match.Index, match.Length) : null;
    }

    /// <summary>True for a call that renders another view.</summary>
    private static bool RendersView(ExpressionSyntax value) =>
        (value is AwaitExpressionSyntax awaited ? awaited.Expression : value) is InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Expression: IdentifierNameSyntax owner, Name.Identifier.ValueText: var method } }
        && (owner.Identifier.ValueText, method) is ("Html", "Partial" or "PartialAsync") or ("Component", "InvokeAsync");

    /// <summary>
    /// True for <c>@RenderBody()</c> and <c>@RenderSection(...)</c> in a layout. ASP.NET Core fails every page whose body or section
    /// is not rendered, and without the section nothing changes: a mutant there says nothing about the tests.
    /// </summary>
    private static bool RendersLayoutPart(ExpressionSyntax value) =>
        (value is AwaitExpressionSyntax awaited ? awaited.Expression : value) is InvocationExpressionSyntax { Expression: IdentifierNameSyntax { Identifier.ValueText: "RenderBody" or "RenderSection" or "RenderSectionAsync" } };

    /// <summary>The call of a statement such as <c>WriteLiteral("...");</c>, when the generator wrote it.</summary>
    private InvocationExpressionSyntax? GeneratedCall(StatementSyntax statement) =>
        statement is ExpressionStatementSyntax { Expression: InvocationExpressionSyntax { Expression: IdentifierNameSyntax name } call } && Map(name) is null ? call : null;

    private static string? NameOf(InvocationExpressionSyntax? call) => (call?.Expression as IdentifierNameSyntax)?.Identifier.ValueText;

    /// <summary>The call in <c>__tagHelperExecutionContext = __tagHelperScopeManager.Begin(...);</c>, or in the same with End.</summary>
    private static InvocationExpressionSyntax? IsTagHelperScope(StatementSyntax statement, string method) =>
        statement is ExpressionStatementSyntax { Expression: AssignmentExpressionSyntax { Right: InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Expression: IdentifierNameSyntax { Identifier.ValueText: "__tagHelperScopeManager" } } called } call } }
        && called.Name.Identifier.ValueText == method
            ? call
            : null;

    /// <summary>The first statement from <paramref name="from"/> that matches, or the last one of all.</summary>
    private static int IndexOf(IReadOnlyList<StatementSyntax> statements, int from, Func<StatementSyntax, bool> matches) =>
        Math.Min(from + statements.Skip(from).TakeWhile(s => !matches(s)).Count(), statements.Count - 1);

    [GeneratedRegex(@"@\*[\s\S]*?\*@", RegexOptions.CultureInvariant)]
    private static partial Regex RazorComment();
}
