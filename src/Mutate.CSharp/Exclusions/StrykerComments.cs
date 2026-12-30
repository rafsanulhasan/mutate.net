using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using MutateNet.Core;

namespace MutateNet.CSharp.Exclusions;

/// <summary>
/// Reads Stryker.NET's comments, <c>// Stryker disable [once] mutators : reason</c> and <c>// Stryker restore [once] mutators</c>, with what
/// they cover there: a comment belongs to the node behind it. With <c>once</c> it covers that node; without, everything from there to the end
/// of the block or member that the node is in. A new "disable" takes the place of the one before it.
/// </summary>
internal sealed partial class StrykerComments
{
    private sealed record Filter(HashSet<string> Names, int Line, string? Reason);

    /// <summary>What is off in a block or member; a nested one starts with a copy.</summary>
    private sealed class Context
    {
        public Filter? Off { get; set; }
    }

    private static readonly string[] s_all =
    [
        "statement", "arithmetic", "block", "equality", "boolean", "logical", "assignment", "unary", "update", "checked", "linq", "string",
        "bitwise", "initializer", "regex", "nullcoalescing", "math", "stringmethod", "conditional", "collectionexpression",
    ];

    private readonly string _file;
    private readonly SourceText _text;
    private readonly List<(int Position, Filter? Off)> _marks = [];
    private readonly List<ExclusionProblem> _problems = [];
    private readonly HashSet<int> _read = [];

    private StrykerComments(string file, SourceText text) => (_file, _text) = (file, text);

    /// <summary>What the comments of a file leave out.</summary>
    public static (IReadOnlyList<MutantExclusion> Exclusions, IReadOnlyList<ExclusionProblem> Problems) Find(string file, SyntaxTree tree, CancellationToken cancellationToken)
    {
        SourceText text = tree.GetText(cancellationToken);
        if (!text.ToString().Contains("Stryker", StringComparison.OrdinalIgnoreCase))
        {
            return ([], []);
        }

        var comments = new StrykerComments(file, text);
        comments.Walk(tree.GetRoot(cancellationToken), new Context());
        return ([.. comments.Exclusions()], comments._problems);
    }

    private void Walk(SyntaxNode node, Context context)
    {
        if (StartsContext(node))
        {
            context = new Context { Off = context.Off };
        }

        SyntaxToken first = node.GetFirstToken(includeZeroWidth: true);
        foreach (SyntaxTrivia trivia in first.GetPreviousToken(includeZeroWidth: true).TrailingTrivia.Concat(node.GetLeadingTrivia()))
        {
            if (trivia.IsKind(SyntaxKind.SingleLineCommentTrivia) || trivia.IsKind(SyntaxKind.MultiLineCommentTrivia))
            {
                context = Read(trivia, context);
            }
        }

        Mark(node.SpanStart, context.Off);
        foreach (SyntaxNode child in node.ChildNodes())
        {
            Walk(child, context);
            Mark(child.Span.End, context.Off);
        }
    }

    private static bool StartsContext(SyntaxNode node) => node
        is BlockSyntax or AccessorDeclarationSyntax or LocalFunctionStatementSyntax or AnonymousFunctionExpressionSyntax or ConstructorInitializerSyntax
        or (MemberDeclarationSyntax and not GlobalStatementSyntax)
        || (node.Parent is InvocationExpressionSyntax call && node == call.ArgumentList);

    private Context Read(SyntaxTrivia trivia, Context context)
    {
        Match match = Comment().Match(trivia.ToString().TrimStart('/', '*').TrimEnd('/', '*'));
        if (!match.Success)
        {
            return context;
        }

        int line = _text.Lines.GetLinePosition(trivia.SpanStart).Line + 1;
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (string name in match.Groups["names"].Value.Split(',', StringSplitOptions.TrimEntries).Select(n => n.ToLowerInvariant()))
        {
            if (name == "all")
            {
                names.UnionWith(s_all);
            }
            else if (s_all.Contains(name))
            {
                names.Add(name);
            }
            else if (_read.Add(trivia.SpanStart)) // every node that starts here reads it again
            {
                _problems.Add(new(_file, line, $"'{name}' is no mutator of Stryker.NET, so the comment does not leave it out.", IsError: false));
            }
        }

        if (match.Groups["once"].Success)
        {
            context = new Context { Off = context.Off };
        }

        string reason = match.Groups["reason"].Value.Trim();
        context.Off = match.Groups["mode"].Value.Equals("disable", StringComparison.OrdinalIgnoreCase)
            ? new Filter(names, line, reason.Length == 0 ? null : reason)
            : context.Off is { } off ? off with { Names = off.Names.Except(names).ToHashSet(StringComparer.Ordinal) } : null;
        return context;
    }

    private void Mark(int position, Filter? off)
    {
        if (_marks.Count > 0 && _marks[^1].Position == position)
        {
            _marks.RemoveAt(_marks.Count - 1);
        }

        if (_marks.Count == 0 || _marks[^1].Off != off)
        {
            _marks.Add((position, off));
        }
    }

    private IEnumerable<MutantExclusion> Exclusions()
    {
        for (int i = 0; i < _marks.Count; i++)
        {
            (int position, Filter? off) = _marks[i];
            if (off is null || off.Names.Count == 0)
            {
                continue;
            }

            LinePosition start = _text.Lines.GetLinePosition(position);
            LinePosition end = i + 1 < _marks.Count ? _text.Lines.GetLinePosition(_marks[i + 1].Position) : new LinePosition(int.MaxValue - 1, 0);
            yield return new(
                _file, start.Line + 1, start.Character + 1, end.Line + 1, end.Character + 1,
                off.Names.Count == s_all.Length ? [] : [.. off.Names.SelectMany(StrykerMutators.Map)],
                "a Stryker comment", _file, off.Line) { Reason = off.Reason };
        }
    }

    [GeneratedRegex(@"^\s*Stryker\s*(?<mode>disable|restore)\s*(?<once>once)?\s*(?<names>[^:]*?)\s*(?::(?<reason>.*))?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Singleline)]
    private static partial Regex Comment();
}
