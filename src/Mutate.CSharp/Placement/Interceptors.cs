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

        ILookup<SyntaxTree, string> attributes = compilation.SyntaxTrees
            .SelectMany(tree => Attributes(tree, cancellationToken).Select(a => (tree, a.Location)))
            .ToLookup(a => a.tree, a => a.Location);
        if (attributes.Count == 0)
        {
            return null;
        }

        HashSet<string> locations = [.. attributes.SelectMany(a => a)];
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

            // The name carries the mark: a mutant that calls another method is not intercepted.
            SyntaxNode marked = root.ReplaceTokens(calls.Keys, (token, _) => token.WithAdditionalAnnotations(new SyntaxAnnotation(CallAnnotationKind, calls[token])));
            compilation = compilation.ReplaceSyntaxTree(tree, tree.WithRootAndOptions(marked, tree.Options));
        }

        return new Interceptors([.. attributes.Select(a => (a.Key, a.Key))]);
    }

    /// <summary>Points the interceptors at where the calls are in <paramref name="compilation"/>, whose trees hold the mutants.</summary>
    public CSharpCompilation Apply(CSharpCompilation compilation, CancellationToken cancellationToken)
    {
        ILookup<string?, string> moved = compilation.SyntaxTrees
            .SelectMany(tree => Calls(compilation, tree, cancellationToken))
            .ToLookup(c => (string?)c.Original, c => c.Location.Data);
        for (int i = 0; i < _trees.Count; i++)
        {
            (SyntaxTree original, SyntaxTree current) = _trees[i];
            SyntaxNode root = original.GetRoot(cancellationToken);
            root = root.ReplaceNodes(
                root.DescendantNodes().OfType<AttributeListSyntax>(),
                (list, _) => list.WithAttributes(SyntaxFactory.SeparatedList(
                    list.Attributes.SelectMany(attribute => moved[LocationOf(attribute)].Select(l => At(attribute, l)).DefaultIfEmpty(attribute)))));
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
    public static (SyntaxTree Tree, InvocationExpressionSyntax Call)? CallOf(Diagnostic diagnostic, CSharpCompilation compilation, CancellationToken cancellationToken)
    {
        if (diagnostic.Location.SourceTree is not { } tree)
        {
            return null;
        }

        string? location = Attributes(tree, cancellationToken).SingleOrDefault(a => a.Attribute.Span.Contains(diagnostic.Location.SourceSpan)).Location;
        return compilation.SyntaxTrees
            .SelectMany(source => Calls(compilation, source, cancellationToken).Where(c => c.Location.Data == location).Select(c => ((SyntaxTree, InvocationExpressionSyntax)?)(source, c.Call)))
            .SingleOrDefault();
    }

    private static IEnumerable<(string Original, InterceptableLocation Location, InvocationExpressionSyntax Call)> Calls(CSharpCompilation compilation, SyntaxTree tree, CancellationToken cancellationToken)
    {
        SemanticModel model = compilation.GetSemanticModel(tree);
        foreach (SyntaxToken name in tree.GetRoot(cancellationToken).GetAnnotatedTokens(CallAnnotationKind))
        {
            foreach (SyntaxAnnotation mark in name.GetAnnotations(CallAnnotationKind))
            {
                if (name.Parent!.FirstAncestorOrSelf<InvocationExpressionSyntax>() is { } call && NameOf(call) == name
                    && model.GetInterceptableLocation(call, cancellationToken) is { } location)
                {
                    yield return (mark.Data!, location, call);
                }
            }
        }
    }

    private static SyntaxToken? NameOf(InvocationExpressionSyntax call) => call.Expression switch
    {
        MemberAccessExpressionSyntax access => access.Name.Identifier,
        MemberBindingExpressionSyntax binding => binding.Name.Identifier,
        _ => (call.Expression as SimpleNameSyntax)?.Identifier,
    };

    private static IEnumerable<(AttributeSyntax Attribute, string Location)> Attributes(SyntaxTree tree, CancellationToken cancellationToken) =>
        tree.GetRoot(cancellationToken).DescendantNodes().OfType<AttributeSyntax>()
            .Select(a => (Attribute: a, Location: LocationOf(a)!))
            .Where(a => a.Location is not null);

    /// <summary>The location that an <c>[InterceptsLocation]</c> holds; null for any other attribute.</summary>
    private static string? LocationOf(AttributeSyntax attribute) =>
        LastName(attribute.Name) is AttributeName or AttributeName + "Attribute"
            && attribute.ArgumentList is { Arguments: [_, { Expression: LiteralExpressionSyntax { Token.Value: string location } }] }
            ? location
            : null;

    private static string LastName(NameSyntax name) => name switch
    {
        QualifiedNameSyntax qualified => qualified.Right.Identifier.ValueText,
        AliasQualifiedNameSyntax alias => alias.Name.Identifier.ValueText,
        _ => ((SimpleNameSyntax)name).Identifier.ValueText,
    };

    private static AttributeSyntax At(AttributeSyntax attribute, string location) =>
        attribute.ReplaceNode(
            attribute.ArgumentList!.Arguments[1].Expression,
            SyntaxFactory.LiteralExpression(SyntaxKind.StringLiteralExpression, SyntaxFactory.Literal(location)));
}
