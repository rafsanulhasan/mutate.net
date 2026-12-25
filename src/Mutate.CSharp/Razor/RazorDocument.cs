using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace MutateNet.CSharp.Razor;

/// <summary>What a call on the generated <c>__builder</c> renders.</summary>
internal enum RenderCallKind
{
    /// <summary>A call no mutator looks at (a component's tag, close, whitespace).</summary>
    Other,

    /// <summary>The opening tag of an HTML element.</summary>
    Element,

    /// <summary><c>@onclick="..."</c>, or an <c>EventCallback</c> parameter of a component.</summary>
    EventHandler,

    /// <summary>The handler that <c>@bind</c> generates.</summary>
    BindHandler,

    /// <summary><c>@onclick:preventDefault</c> or <c>@onclick:stopPropagation</c> without a value.</summary>
    EventModifier,

    /// <summary>An attribute whose value has C# in it, or <c>@attributes</c>.</summary>
    DynamicAttribute,

    /// <summary>An attribute written as plain HTML.</summary>
    StaticAttribute,

    /// <summary>A parameter of a component.</summary>
    Parameter,

    /// <summary><c>ChildContent</c> or another <c>RenderFragment</c> written as markup inside a component.</summary>
    ChildContent,

    /// <summary><c>@expression</c>.</summary>
    Output,

    /// <summary>Text or elements without any C#.</summary>
    StaticMarkup,

    /// <summary><c>@key</c>.</summary>
    Key,

    /// <summary><c>@ref</c>.</summary>
    Reference,

    /// <summary><c>@rendermode</c>.</summary>
    RenderMode,
}

/// <summary>A call on the generated render tree builder and the part of the <c>.razor</c> file it comes from.</summary>
internal readonly record struct RenderCall(RenderCallKind Kind, TextSpan Span);

/// <summary>
/// One <c>.razor</c> or <c>.cshtml</c> file behind a tree the Razor source generator produced. It tells the C# a person wrote (the
/// generator copies it and maps it with <c>#line</c>) from generated plumbing, and finds where in the <c>.razor</c> file
/// a node or a render tree call comes from. A position counts as mapped only when the <c>.razor</c> file really has the
/// token's text there, so nothing is ever reported at a wrong place.
/// </summary>
internal sealed partial class RazorDocument
{
    private const string ViewOutput = "_cshtml.g.cs";

    private readonly SyntaxTree _tree;
    private readonly Dictionary<InvocationExpressionSyntax, RenderCall> _calls = [];

    private RazorDocument(SyntaxTree tree, string path, SourceText text, CancellationToken cancellationToken)
    {
        _tree = tree;
        Path = path;
        Text = text;
        Source = text.ToString();
        _uncommented = RazorComment().Replace(Source, m => new string(' ', m.Length));
        if (IsView(path))
        {
            ReadViews(tree.GetRoot(cancellationToken), cancellationToken);
        }
        else
        {
            ReadRenderCalls(tree.GetRoot(cancellationToken), cancellationToken);
        }
    }

    /// <summary>The <c>.razor</c> file's path, as the generator recorded it.</summary>
    public string Path { get; }

    /// <summary>The <c>.razor</c> file's text.</summary>
    public SourceText Text { get; }

    private string Source { get; }

    /// <summary>
    /// True for a path the Razor source generator gives the code of a component (<c>Pages_Index_razor.g.cs</c>,
    /// <c>..._razor.decl.g.cs</c>) or of a page or view (<c>Index_cshtml.g.cs</c>).
    /// </summary>
    public static bool IsRazorOutput(string path) =>
        path.EndsWith("_razor.g.cs", StringComparison.OrdinalIgnoreCase) || path.EndsWith("_razor.decl.g.cs", StringComparison.OrdinalIgnoreCase)
        || path.EndsWith(ViewOutput, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The path of the <c>.razor</c> or <c>.cshtml</c> file <paramref name="tree"/> was generated from, or null when it is not
    /// Razor's code (or only repeats <c>_Imports.razor</c> or <c>_ViewImports.cshtml</c>).
    /// </summary>
    public static string? SourcePath(SyntaxTree tree, CancellationToken cancellationToken)
    {
        if (!IsRazorOutput(tree.FilePath))
        {
            return null;
        }

        string extension = tree.FilePath.EndsWith(ViewOutput, StringComparison.OrdinalIgnoreCase) ? ".cshtml" : ".razor";
        for (DirectiveTriviaSyntax? directive = tree.GetRoot(cancellationToken).GetFirstDirective(); directive is not null; directive = directive.GetNextDirective())
        {
            string? file = directive switch
            {
                PragmaChecksumDirectiveTriviaSyntax checksum => checksum.File.ValueText,
                LineSpanDirectiveTriviaSyntax span => span.File.ValueText,
                LineDirectiveTriviaSyntax line => line.File.ValueText,
                _ => null,
            };
            if (file is not null && file.EndsWith(extension, StringComparison.OrdinalIgnoreCase) && !IsImports(file))
            {
                return file;
            }
        }

        return null;
    }

    /// <summary>Reads the <c>.razor</c> file at <paramref name="path"/> (from <see cref="SourcePath"/>); null when it is gone.</summary>
    public static RazorDocument? Open(SyntaxTree tree, string path, Func<string, SourceText?> read, CancellationToken cancellationToken) =>
        read(path) is { } text ? new RazorDocument(tree, path, text, cancellationToken) : null;

    /// <summary>The default reader of <c>.razor</c> files.</summary>
    public static SourceText? ReadFile(string path)
    {
        try
        {
            using FileStream stream = File.OpenRead(path);
            return SourceText.From(stream);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// Where <paramref name="node"/> is written in the <c>.razor</c> file, or null when the generator made it up. A block or
    /// statement counts when its first and last tokens are the person's, whatever markup lies between them.
    /// </summary>
    public TextSpan? Map(SyntaxNode node) =>
        Map(node.GetFirstToken()) is { } first && Map(node.GetLastToken()) is { } last && last.End > first.Start
            ? TextSpan.FromBounds(first.Start, last.End)
            : null;

    /// <summary>The render tree call that <paramref name="invocation"/> is; <see cref="RenderCallKind.Other"/> when it is none.</summary>
    public RenderCall Call(InvocationExpressionSyntax invocation) => _calls.GetValueOrDefault(invocation);

    /// <summary>The innermost render tree call around <paramref name="node"/>.</summary>
    public RenderCall EnclosingCall(SyntaxNode node)
    {
        foreach (SyntaxNode ancestor in node.AncestorsAndSelf())
        {
            if (ancestor is InvocationExpressionSyntax invocation && _calls.TryGetValue(invocation, out RenderCall call))
            {
                return call;
            }
        }

        return default;
    }

    private static bool IsImports(string file) =>
        file[(file.LastIndexOfAny(['/', '\\']) + 1)..] is var name
        && (name.Equals("_Imports.razor", StringComparison.OrdinalIgnoreCase) || name.Equals("_ViewImports.cshtml", StringComparison.OrdinalIgnoreCase));

    private TextSpan? Map(SyntaxToken token)
    {
        if (_tree.GetLineVisibility(token.SpanStart) != LineVisibility.Visible)
        {
            return null;
        }

        FileLinePositionSpan mapped = _tree.GetMappedLineSpan(token.Span);
        if (!string.Equals(mapped.Path, Path, StringComparison.OrdinalIgnoreCase) || mapped.StartLinePosition.Line >= Text.Lines.Count)
        {
            return null;
        }

        int start = Text.Lines[mapped.StartLinePosition.Line].Start + mapped.StartLinePosition.Character;
        var span = new TextSpan(start, token.Span.Length);
        return span.End <= Text.Length && Text.ToString(span) == token.Text ? span : null;
    }

    /// <summary>
    /// Follows the generated calls in document order, keeping the opening tag they belong to, and finds each one's text.
    /// The generator maps only C#, so tags, attribute names and static text are searched for from the last known place.
    /// </summary>
    private void ReadRenderCalls(SyntaxNode root, CancellationToken cancellationToken)
    {
        int cursor = 0;
        var open = new Stack<(int Tag, bool IsComponent)>();
        foreach (SyntaxNode node in root.DescendantNodes())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (node is not InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Expression: IdentifierNameSyntax receiver } access } invocation
                || !receiver.Identifier.ValueText.StartsWith("__builder", StringComparison.Ordinal))
            {
                if (node is IdentifierNameSyntax or LiteralExpressionSyntax && Map(node) is { } user)
                {
                    cursor = Math.Max(cursor, user.End);
                }

                continue;
            }

            SeparatedSyntaxList<ArgumentSyntax> arguments = invocation.ArgumentList.Arguments;
            (int Tag, bool IsComponent) element = open.Count > 0 ? open.Peek() : (-1, default);
            switch (access.Name.Identifier.ValueText)
            {
                case "OpenElement" or "OpenComponent":
                    bool component = access.Name is GenericNameSyntax;
                    string? name = access.Name is GenericNameSyntax { TypeArgumentList.Arguments: [var type] }
                        ? SimpleName(type)
                        : Literal(arguments, 1);
                    int tag = name is null ? -1 : Find($@"<{(component ? @"(?:[\w.]+\.)?" : "")}{Regex.Escape(name)}(?![\w-])", cursor)?.Start ?? -1;
                    if (tag >= 0)
                    {
                        cursor = tag + 1;
                        if (!component)
                        {
                            Add(RenderCallKind.Element, new TextSpan(tag, 1 + name!.Length));
                        }
                    }

                    open.Push((tag, component));
                    break;

                case "CloseElement" or "CloseComponent":
                    open.TryPop(out _);
                    break;

                case "AddMarkupContent":
                case "AddContent" when Literal(arguments, 1) is not null:
                    string? markup = Literal(arguments, 1)?.Trim();
                    if (!string.IsNullOrEmpty(markup) && FindText(markup, cursor) is { } found)
                    {
                        cursor = found.End;
                        Add(RenderCallKind.StaticMarkup, found);
                    }

                    break;

                case "AddContent" when arguments.Count > 1 && MappedPart(arguments[1]) is { } output:
                    Add(RenderCallKind.Output, WithAt(output));
                    break;

                case "SetKey":
                    AddAttribute(RenderCallKind.Key, "@key", invocation);
                    break;

                case "AddElementReferenceCapture" or "AddComponentReferenceCapture":
                    AddAttribute(RenderCallKind.Reference, "@ref", invocation);
                    break;

                case "AddComponentRenderMode":
                    AddAttribute(RenderCallKind.RenderMode, "@rendermode", invocation);
                    break;

                case "AddMultipleAttributes":
                    AddAttribute(RenderCallKind.DynamicAttribute, "@attributes", invocation);
                    break;

                case "AddEventPreventDefaultAttribute" when Literal(arguments, 1) is { } prevented && MappedPart(arguments[^1]) is null:
                    AddAttribute(RenderCallKind.EventModifier, $"@{prevented}:preventDefault", invocation);
                    break;

                case "AddEventStopPropagationAttribute" when Literal(arguments, 1) is { } stopped && MappedPart(arguments[^1]) is null:
                    AddAttribute(RenderCallKind.EventModifier, $"@{stopped}:stopPropagation", invocation);
                    break;

                case "AddAttribute" or "AddComponentParameter" when arguments.Count > 1:
                    ReadAttribute(invocation, arguments, element, Add, AddAttribute);
                    break;
            }

            void Add(RenderCallKind kind, TextSpan span) => _calls[invocation] = new RenderCall(kind, span);

            void AddAttribute(RenderCallKind kind, string name, SyntaxNode value)
            {
                if (element.Tag >= 0 && FindAttribute(name, element.Tag, value) is { } span)
                {
                    Add(kind, span);
                }
            }
        }
    }

    private void ReadAttribute(
        InvocationExpressionSyntax invocation,
        SeparatedSyntaxList<ArgumentSyntax> arguments,
        (int Tag, bool IsComponent) element,
        Action<RenderCallKind, TextSpan> add,
        Action<RenderCallKind, string, SyntaxNode> addAttribute)
    {
        ExpressionSyntax? value = arguments.Count > 2 ? arguments[2].Expression : null;
        bool isHandler = value is not null && Calls(value, "Create", "Factory");
        if (value is CastExpressionSyntax cast && cast.Type.ToString().Contains("RenderFragment", StringComparison.Ordinal))
        {
            // <Row Context="r">...</Row> has a tag of its own; plain child content is shown at the component's tag.
            if (element.Tag >= 0)
            {
                string component = OpeningTag().Match(Source, element.Tag).Value;
                int end = Find($"</{Regex.Escape(component[1..])}>", element.Tag)?.Start ?? Text.Length;
                TextSpan span = Literal(arguments, 1) is { } fragment
                    && new Regex($"<{Regex.Escape(fragment)}(?![\\w-])", RegexOptions.CultureInvariant).Match(Source, element.Tag, end - element.Tag) is { Success: true } tag
                        ? new TextSpan(tag.Index, tag.Length)
                        : new TextSpan(element.Tag, component.Length);
                add(RenderCallKind.ChildContent, span);
            }

            return;
        }

        if (Literal(arguments, 1) is not { } name)
        {
            // nameof(Component.Parameter), with the parameter's name mapped. What @bind-Value adds on its own
            // (ValueChanged, ValueExpression) is not mapped, and is left to the binding's mutators.
            if (arguments[1].Expression is InvocationExpressionSyntax { ArgumentList.Arguments: [{ Expression: MemberAccessExpressionSyntax parameter }] }
                && Map(parameter.Name) is { } written)
            {
                add(isHandler ? RenderCallKind.EventHandler : RenderCallKind.Parameter, AttributeAt(written.Start, written.End, invocation.ArgumentList.Arguments[2]));
            }

            return;
        }

        if (value is not null && Calls(value, "CreateBinder", "Factory"))
        {
            addAttribute(RenderCallKind.BindHandler, "@bind", value);
        }
        else if (isHandler)
        {
            addAttribute(RenderCallKind.EventHandler, element.IsComponent ? name : "@" + name, value!);
        }
        else if (value is not null && Calls(value, "FormatValue", "BindConverter"))
        {
            addAttribute(RenderCallKind.DynamicAttribute, "@bind", value);
        }
        else
        {
            bool dynamic = value is not null && MappedPart(value) is not null;
            addAttribute(
                element.IsComponent ? RenderCallKind.Parameter : dynamic ? RenderCallKind.DynamicAttribute : RenderCallKind.StaticAttribute,
                name,
                invocation);
        }
    }

    /// <summary>True when the expression holds a call to <c>...<paramref name="type"/>.<paramref name="method"/>(...)</c> that the generator wrote.</summary>
    private bool Calls(ExpressionSyntax expression, string method, string type) =>
        expression.DescendantNodesAndSelf(n => n is not AnonymousFunctionExpressionSyntax).Any(n =>
            n is InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax access }
            && access.Name.Identifier.ValueText == method
            && access.Expression is MemberAccessExpressionSyntax { Name.Identifier.ValueText: var owner } && owner == type
            && Map(access.Name) is null);

    /// <summary>The span from the first to the last mapped token in <paramref name="node"/>.</summary>
    private TextSpan? MappedPart(SyntaxNode node)
    {
        TextSpan? result = null;
        foreach (SyntaxToken token in node.DescendantTokens())
        {
            if (Map(token) is { } span)
            {
                result = result is { } previous ? TextSpan.FromBounds(Math.Min(previous.Start, span.Start), Math.Max(previous.End, span.End)) : span;
            }
        }

        return result;
    }

    private TextSpan? FindAttribute(string name, int tag, SyntaxNode? value)
    {
        // The name as written after whitespace in the opening tag: class=, @onclick=, @bind-value=, a bare @onclick:preventDefault.
        string bind = name == "@bind" ? @"(?:-[\w]+)?" : "";
        return Find($@"(?<=\s){Regex.Escape(name)}{bind}(?=[\s=/>])", tag) is { } found && StaysInTag(tag, found.Start)
            // The handler of a binding also holds the code of @bind:after, another attribute: only the quoted text counts.
            ? AttributeAt(found.Start, found.End, name == "@bind" ? null : value)
            : null;
    }

    /// <summary>
    /// False when another tag opens between the two positions outside quotes: the name was found in a later element,
    /// not in this one's opening tag.
    /// </summary>
    private bool StaysInTag(int tag, int position)
    {
        char quote = '\0';
        for (int i = tag + 1; i != position; i++)
        {
            char c = Text[i];
            if (quote != '\0')
            {
                quote = c == quote ? '\0' : quote;
            }
            else if (c is '"' or '\'')
            {
                quote = c;
            }
            else if (c == '<' && (char.IsAsciiLetter(Text[i + 1]) || Text[i + 1] == '/'))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>The whole attribute whose name is at the given place: up to the end of its mapped value, or of its quoted text.</summary>
    private TextSpan AttributeAt(int start, int nameEnd, SyntaxNode? value)
    {
        int end = nameEnd;
        if (end < Text.Length && Text[end] == '=')
        {
            end++;
            char quote = end < Text.Length && Text[end] is '"' or '\'' ? Text[end] : '\0';
            int from = value is not null && MappedPart(value) is { } mapped && mapped.Start >= end ? mapped.End : quote == '\0' ? end : end + 1;
            end = from;
            while (end < Text.Length && (quote == '\0' ? !char.IsWhiteSpace(Text[end]) && Text[end] is not ('>' or '/') : Text[end] != quote))
            {
                end++;
            }

            if (quote != '\0' && end < Text.Length)
            {
                end++;
            }
        }

        return TextSpan.FromBounds(start, end);
    }

    /// <summary>Extends an output expression with the <c>@</c> or <c>@( )</c> around it.</summary>
    private TextSpan WithAt(TextSpan span)
    {
        int start = span.Start, end = span.End;
        if (start >= 2 && Text[start - 1] == '(' && Text[start - 2] == '@' && end < Text.Length && Text[end] == ')')
        {
            return TextSpan.FromBounds(start - 2, end + 1);
        }

        return start >= 1 && Text[start - 1] == '@' ? TextSpan.FromBounds(start - 1, end) : span;
    }

    private TextSpan? FindText(string text, int from)
    {
        string source = Source;
        int index = source.IndexOf(text, from, StringComparison.Ordinal);
        if (index >= 0)
        {
            return new TextSpan(index, text.Length);
        }

        // The generator can write the text another way (line ends, attribute quotes): its first tag or word still marks the place.
        Match first = FirstPiece().Match(text);
        index = first.Success ? source.IndexOf(first.Value, from, StringComparison.Ordinal) : -1;
        return index >= 0 ? new TextSpan(index, first.Length) : null;
    }

    private TextSpan? Find(string pattern, int from)
    {
        Match match = new Regex(pattern, RegexOptions.CultureInvariant).Match(Source, from);
        return match.Success ? new TextSpan(match.Index, match.Length) : null;
    }

    private static string? Literal(SeparatedSyntaxList<ArgumentSyntax> arguments, int index) =>
        arguments.Count > index && arguments[index].Expression is LiteralExpressionSyntax { RawKind: (int)SyntaxKind.StringLiteralExpression } literal
            ? literal.Token.ValueText
            : null;

    private static string? SimpleName(TypeSyntax type) => type switch
    {
        SimpleNameSyntax simple => simple.Identifier.ValueText,
        QualifiedNameSyntax qualified => qualified.Right.Identifier.ValueText,
        AliasQualifiedNameSyntax alias => alias.Name.Identifier.ValueText,
        _ => null,
    };

    [GeneratedRegex(@"\G<[\w.]+", RegexOptions.CultureInvariant)]
    private static partial Regex OpeningTag();

    [GeneratedRegex(@"^(?:<[\w-]+|[^\s<]+)", RegexOptions.CultureInvariant)]
    private static partial Regex FirstPiece();
}
