using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace MutateNet.CSharp.Placement;

/// <summary>
/// Keeps C# interceptors working in mutated files. A source generator (ReactiveUI's bindings, minimal APIs, configuration
/// binding) names each call it replaces by the file's hash and the call's position, in
/// <c>[InterceptsLocation(1, "...")]</c>. Placing mutants changes both, and it copies calls: every copy needs a location of its own.
/// </summary>
internal sealed class Interceptors
{
    private const string AttributeName = "InterceptsLocation";
    private const string CallAnnotationKind = "MutateNet.InterceptedCall";

    /// <summary>The generated trees as the generator wrote them, and as they are in the compilation now.</summary>
    private readonly List<(SyntaxTree Original, SyntaxTree Current)> _trees;

    private Interceptors(List<(SyntaxTree, SyntaxTree)> trees) => _trees = trees;

    /// <summary>
    /// Marks the intercepted calls of <paramref name="compilation"/>, so that every copy a mutant makes of one is known. Null
    /// when nothing is intercepted, which leaves the compilation as it is.
    /// </summary>
    public static Interceptors? Track(ref CSharpCompilation compilation, CancellationToken cancellationToken)
    {
        if (compilation.SyntaxTrees.FirstOrDefault()?.Options.Features.Keys.Any(k => k.StartsWith("Interceptors", StringComparison.Ordinal)) != true)
        {
            return null;
        }

        var trees = new List<(SyntaxTree, SyntaxTree)>();
        var locations = new HashSet<string>(StringComparer.Ordinal);
        foreach (SyntaxTree tree in compilation.SyntaxTrees)
        {
            int before = locations.Count;
            locations.UnionWith(Attributes(tree, cancellationToken).Select(a => a.Location));
            if (locations.Count > before)
            {
                trees.Add((tree, tree));
            }
        }

        if (trees.Count == 0)
        {
            return null;
        }

        CSharpCompilation original = compilation;
        foreach (SyntaxTree tree in original.SyntaxTrees)
        {
            SemanticModel model = original.GetSemanticModel(tree);
            SyntaxNode root = tree.GetRoot(cancellationToken);
            var calls = new Dictionary<SyntaxToken, string>();
            foreach (InvocationExpressionSyntax call in root.DescendantNodes().OfType<InvocationExpressionSyntax>())
            {
                if (NameOf(call) is { } name && model.GetInterceptableLocation(call, cancellationToken) is { } location && locations.Contains(location.Data))
                {
                    calls.Add(name, location.Data);
                }
            }

            if (calls.Count > 0)
            {
                // The name carries the mark: a mutant that calls another method is not intercepted.
                SyntaxNode marked = root.ReplaceTokens(calls.Keys, (token, _) => token.WithAdditionalAnnotations(new SyntaxAnnotation(CallAnnotationKind, calls[token])));
                compilation = compilation.ReplaceSyntaxTree(tree, tree.WithRootAndOptions(marked, tree.Options));
            }
        }

        return new Interceptors(trees);
    }

    /// <summary>Points the interceptors at where the calls are in <paramref name="compilation"/>, whose trees hold the mutants.</summary>
    public CSharpCompilation Apply(CSharpCompilation compilation, CancellationToken cancellationToken)
    {
        ILookup<string, string> moved = compilation.SyntaxTrees
            .SelectMany(tree => Calls(compilation, tree, cancellationToken))
            .ToLookup(c => c.Original, c => c.Location.Data, StringComparer.Ordinal);
        for (int i = 0; i < _trees.Count; i++)
        {
            (SyntaxTree original, SyntaxTree current) = _trees[i];
            Dictionary<AttributeSyntax, string> attributes = Attributes(original, cancellationToken).ToDictionary(a => a.Attribute, a => a.Location);
            SyntaxNode root = original.GetRoot(cancellationToken);
            root = root.ReplaceNodes(
                attributes.Keys.Select(a => (AttributeListSyntax)a.Parent!).Distinct(),
                (list, _) => list.WithAttributes(SyntaxFactory.SeparatedList(list.Attributes.SelectMany(attribute =>
                    attributes.TryGetValue(attribute, out string? location) ? moved[location].Select(l => At(attribute, l)) : [attribute]))));

            // A call that every mutant of its place gave up leaves no location, and a list may not be empty.
            root = root.RemoveNodes(root.DescendantNodes().OfType<AttributeListSyntax>().Where(l => l.Attributes.Count == 0), SyntaxRemoveOptions.KeepNoTrivia)!;
            SyntaxTree next = original.WithRootAndOptions(root, original.Options);
            compilation = compilation.ReplaceSyntaxTree(current, next);
            _trees[i] = (original, next);
        }

        return compilation;
    }

    /// <summary>
    /// The call that the interceptor with an error was meant for: a mutant changed its arguments, so the interceptor does
    /// not fit it. Null when the error is about something else.
    /// </summary>
    public (SyntaxTree Tree, InvocationExpressionSyntax Call)? CallOf(Diagnostic diagnostic, CSharpCompilation compilation, CancellationToken cancellationToken)
    {
        if (diagnostic.Location.SourceTree is not { } tree || !_trees.Any(t => t.Current == tree))
        {
            return null;
        }

        foreach ((AttributeSyntax attribute, string location) in Attributes(tree, cancellationToken))
        {
            if (attribute.Span.Contains(diagnostic.Location.SourceSpan))
            {
                foreach (SyntaxTree source in compilation.SyntaxTrees)
                {
                    InvocationExpressionSyntax? call = Calls(compilation, source, cancellationToken).FirstOrDefault(c => c.Location.Data == location).Call;
                    if (call is not null)
                    {
                        return (source, call);
                    }
                }
            }
        }

        return null;
    }

    private static IEnumerable<(string Original, InterceptableLocation Location, InvocationExpressionSyntax Call)> Calls(CSharpCompilation compilation, SyntaxTree tree, CancellationToken cancellationToken)
    {
        SyntaxNode root = tree.GetRoot(cancellationToken);
        if (!root.ContainsAnnotations)
        {
            yield break;
        }

        SemanticModel model = compilation.GetSemanticModel(tree);
        foreach (SyntaxToken name in root.GetAnnotatedTokens(CallAnnotationKind))
        {
            if (name.Parent!.FirstAncestorOrSelf<InvocationExpressionSyntax>() is { } call && NameOf(call) == name
                && model.GetInterceptableLocation(call, cancellationToken) is { } location)
            {
                yield return (name.GetAnnotations(CallAnnotationKind).First().Data!, location, call);
            }
        }
    }

    private static SyntaxToken? NameOf(InvocationExpressionSyntax call) => call.Expression switch
    {
        MemberAccessExpressionSyntax access => access.Name.Identifier,
        MemberBindingExpressionSyntax binding => binding.Name.Identifier,
        SimpleNameSyntax name => name.Identifier,
        _ => null,
    };

    private static IEnumerable<(AttributeSyntax Attribute, string Location)> Attributes(SyntaxTree tree, CancellationToken cancellationToken)
    {
        if (!tree.GetText(cancellationToken).ToString().Contains(AttributeName, StringComparison.Ordinal))
        {
            yield break;
        }

        foreach (AttributeSyntax attribute in tree.GetRoot(cancellationToken).DescendantNodes().OfType<AttributeSyntax>())
        {
            if (LastName(attribute.Name) is AttributeName or AttributeName + "Attribute"
                && attribute.ArgumentList is { Arguments: [_, { Expression: LiteralExpressionSyntax { Token.Value: string location } }] })
            {
                yield return (attribute, location);
            }
        }
    }

    private static string LastName(NameSyntax name) => name switch
    {
        QualifiedNameSyntax qualified => qualified.Right.Identifier.ValueText,
        AliasQualifiedNameSyntax alias => alias.Name.Identifier.ValueText,
        SimpleNameSyntax simple => simple.Identifier.ValueText,
        _ => "",
    };

    private static AttributeSyntax At(AttributeSyntax attribute, string location) =>
        attribute.ReplaceNode(
            attribute.ArgumentList!.Arguments[1].Expression,
            SyntaxFactory.LiteralExpression(SyntaxKind.StringLiteralExpression, SyntaxFactory.Literal(location)));
}
