using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using MutateNet.Core;
using MutateNet.CSharp.Razor;

namespace MutateNet.CSharp.Exclusions;

/// <summary>
/// Finds what <c>[ExcludeFromMutationCoverage]</c> leaves out, in place or with a <c>Scope</c> and <c>Target</c>. The attribute is known by
/// its name, in any namespace: the compiler drops it from the assembly, so it is read from the source.
/// </summary>
internal sealed class AttributeExclusions(CSharpCompilation compilation, Func<SyntaxTree, string> pathOf, IReadOnlyDictionary<SyntaxTree, RazorDocument> razor, CancellationToken cancellationToken)
{
    private const string Name = "ExcludeFromMutationCoverage";
    private const string Form = $"[{Name}]";

    private readonly List<MutantExclusion> _found = [];
    private readonly List<ExclusionProblem> _problems = [];

    public (IReadOnlyList<MutantExclusion> Exclusions, IReadOnlyList<ExclusionProblem> Problems) Find()
    {
        foreach (SyntaxTree tree in compilation.SyntaxTrees)
        {
            if (!tree.GetText(cancellationToken).ToString().Contains(Name, StringComparison.Ordinal))
            {
                continue;
            }

            SemanticModel model = compilation.GetSemanticModel(tree);
            foreach (AttributeSyntax attribute in tree.GetRoot(cancellationToken).DescendantNodes().OfType<AttributeSyntax>().Where(IsExclusion))
            {
                Read(attribute, model);
            }
        }

        return (_found, _problems);
    }

    private static bool IsExclusion(AttributeSyntax attribute) =>
        (attribute.Name switch
        {
            QualifiedNameSyntax qualified => qualified.Right,
            AliasQualifiedNameSyntax alias => alias.Name,
            NameSyntax name => name as SimpleNameSyntax,
        })?.Identifier.ValueText is Name or Name + "Attribute";

    private void Read(AttributeSyntax attribute, SemanticModel model)
    {
        FileLinePositionSpan place = attribute.SyntaxTree.GetMappedLineSpan(attribute.Span, cancellationToken);
        string file = razor.TryGetValue(attribute.SyntaxTree, out RazorDocument? document) ? PathOf(document) : pathOf(attribute.SyntaxTree);
        int line = place.StartLinePosition.Line + 1;
        var mutators = new List<string>();
        var named = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (AttributeArgumentSyntax argument in attribute.ArgumentList?.Arguments ?? default)
        {
            foreach (ExpressionSyntax expression in Values(argument.Expression))
            {
                if (model.GetConstantValue(expression, cancellationToken) is not { HasValue: true, Value: string value })
                {
                    if (argument.NameEquals is null)
                    {
                        _problems.Add(new(file, line, $"{Form}: '{expression}' is no text. Name a mutator, such as \"arith.*\"."));
                    }
                }
                else if (argument.NameEquals is { } name)
                {
                    named[name.Name.Identifier.ValueText] = value;
                }
                else
                {
                    mutators.Add(value);
                }
            }
        }

        var exclusion = new MutantExclusion(null, 0, 0, 0, 0, mutators, Form, file, line)
        {
            Reason = named.GetValueOrDefault("Reason") is { Length: > 0 } reason ? reason : null,
        };
        SyntaxNode owner = attribute.Parent!.Parent!;
        string? scope = named.GetValueOrDefault("Scope");
        string? target = named.GetValueOrDefault("Target");
        if (owner is not CompilationUnitSyntax)
        {
            if (scope is not null || target is not null)
            {
                _problems.Add(new(file, line, $"{Form}: Scope and Target are for [assembly: {Name}] only; here it covers what it stands on."));
            }

            Cover(owner, model, exclusion);
        }
        else if (scope is null && target is null)
        {
            _found.Add(exclusion);
        }
        else
        {
            Global(scope, target, exclusion);
        }
    }

    /// <summary>The values of an argument: its own, or those of an array.</summary>
    private static IEnumerable<ExpressionSyntax> Values(ExpressionSyntax expression) => expression switch
    {
        ArrayCreationExpressionSyntax array => array.Initializer?.Expressions ?? [],
        ImplicitArrayCreationExpressionSyntax array => array.Initializer.Expressions,
        CollectionExpressionSyntax collection => collection.Elements.OfType<ExpressionElementSyntax>().Select(e => e.Expression),
        _ => [expression],
    };

    /// <summary>What an attribute stands on, with every part of a partial type or member.</summary>
    private void Cover(SyntaxNode owner, SemanticModel model, MutantExclusion exclusion)
    {
        ISymbol? symbol = owner is MemberDeclarationSyntax and not BaseFieldDeclarationSyntax ? model.GetDeclaredSymbol(owner, cancellationToken) : null;
        SyntaxNode[] parts = symbol is null ? [] : [.. Parts(symbol)];
        foreach (SyntaxNode part in parts.Contains(owner) ? parts : [owner, .. parts])
        {
            Add(part, null, exclusion);
        }
    }

    private IEnumerable<SyntaxNode> Parts(ISymbol symbol)
    {
        ISymbol[] all = symbol switch
        {
            IMethodSymbol method => [.. new ISymbol?[] { method.PartialDefinitionPart ?? method, method.PartialImplementationPart }.OfType<ISymbol>()],
            IPropertySymbol property => [.. new ISymbol?[] { property.PartialDefinitionPart ?? property, property.PartialImplementationPart }.OfType<ISymbol>()],
            _ => [symbol],
        };
        return all.SelectMany(s => s.DeclaringSyntaxReferences).Select(r => r.GetSyntax(cancellationToken)).Distinct();
    }

    private void Global(string? scope, string? target, MutantExclusion exclusion)
    {
        (string file, int line) = (exclusion.DeclaredFile, exclusion.DeclaredLine);
        if (GlobalSuppression.Check(Form, scope, target) is { } wrong)
        {
            _problems.Add(new(file, line, wrong));
            return;
        }

        int before = _found.Count;
        foreach (ISymbol symbol in DocumentationCommentId.GetSymbolsForDeclarationId(GlobalSuppression.IdOf(target!), compilation))
        {
            if (symbol is INamespaceSymbol @namespace)
            {
                foreach (INamedTypeSymbol type in Types(@namespace, scope!.Length > "namespace".Length))
                {
                    foreach (SyntaxNode part in Parts(type))
                    {
                        Add(part, part.Ancestors().OfType<BaseNamespaceDeclarationSyntax>().LastOrDefault(n => IsWithin(n, @namespace)), exclusion);
                    }
                }
            }
            else
            {
                foreach (SyntaxNode part in Parts(symbol))
                {
                    // The primary constructor's declaration is the type's: only its parameters are the constructor.
                    Add(symbol is IMethodSymbol && part is TypeDeclarationSyntax { ParameterList: { } parameters } ? parameters : part, null, exclusion);
                }
            }
        }

        if (_found.Count == before)
        {
            _problems.Add(new(file, line, GlobalSuppression.NotFound(Form, target!), IsError: false));
        }
    }

    private bool IsWithin(BaseNamespaceDeclarationSyntax declaration, INamespaceSymbol @namespace)
    {
        for (var n = (INamespaceSymbol?)compilation.GetSemanticModel(declaration.SyntaxTree).GetDeclaredSymbol(declaration, cancellationToken); n is not null; n = n.ContainingNamespace)
        {
            if (n.ToDisplayString() == @namespace.ToDisplayString())
            {
                return true;
            }
        }

        return false;
    }

    private static IEnumerable<INamedTypeSymbol> Types(INamespaceSymbol @namespace, bool descendants) =>
        @namespace.GetTypeMembers().Concat(descendants ? @namespace.GetNamespaceMembers().SelectMany(n => Types(n, descendants)) : []);

    private void Add(SyntaxNode node, SyntaxNode? standsAt, MutantExclusion exclusion)
    {
        if (!razor.TryGetValue(node.SyntaxTree, out RazorDocument? document))
        {
            LinePositionSpan lines = node.SyntaxTree.GetLineSpan(node.Span, cancellationToken).Span;
            _found.Add(exclusion with
            {
                File = pathOf(node.SyntaxTree),
                StartLine = lines.Start.Line + 1,
                StartColumn = lines.Start.Character + 1,
                EndLine = lines.End.Line + 1,
                EndColumn = lines.End.Character + 1,
                StandsAt = standsAt is null ? null
                    : standsAt.SyntaxTree.GetLineSpan(standsAt.Span, cancellationToken).StartLinePosition is var start ? (start.Line + 1, start.Character + 1) : null,
            });
        }
        else if (document.Map(node) is { } span)
        {
            LinePositionSpan lines = document.Text.Lines.GetLinePositionSpan(span);
            _found.Add(exclusion with
            {
                File = PathOf(document), StartLine = lines.Start.Line + 1, StartColumn = lines.Start.Character + 1, EndLine = lines.End.Line + 1, EndColumn = lines.End.Character + 1,
            });
        }
        else if (node is BaseTypeDeclarationSyntax)
        {
            // The component or the page: all of its file.
            _found.Add(exclusion with { File = PathOf(document), StartLine = 1, StartColumn = 0, EndLine = int.MaxValue, EndColumn = 1 });
        }
    }

    private string PathOf(RazorDocument document) => pathOf(razor.First(r => r.Value == document).Key);
}
