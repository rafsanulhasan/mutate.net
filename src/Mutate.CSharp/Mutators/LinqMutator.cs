using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using MutateNet.Core;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace MutateNet.CSharp.Mutators;

/// <summary>Swaps LINQ operators with their opposite (<c>First</c> ↔ <c>Last</c>, <c>Any</c> ↔ <c>All</c>, ...).</summary>
internal sealed class LinqMutator : IMutator
{
    private static readonly (string From, string To)[] s_pairs =
    [
        ("First", "Last"), ("FirstOrDefault", "LastOrDefault"),
        ("Any", "All"),
        ("OrderBy", "OrderByDescending"), ("ThenBy", "ThenByDescending"), ("Order", "OrderDescending"),
        ("Skip", "Take"), ("SkipWhile", "TakeWhile"), ("SkipLast", "TakeLast"),
        ("Min", "Max"), ("MinBy", "MaxBy"),
        ("Union", "Intersect"), ("UnionBy", "IntersectBy"), ("Concat", "Except"), ("Prepend", "Append"),
        ("ElementAt", "ElementAtOrDefault"),
    ];

    /// <summary>One-way changes: a throwing operator to its default-returning twin and back, sums, and removals.</summary>
    private static readonly (string From, string To)[] s_oneWay =
    [
        ("First", "FirstOrDefault"), ("FirstOrDefault", "First"),
        ("Last", "LastOrDefault"), ("LastOrDefault", "Last"),
        ("Single", "SingleOrDefault"), ("SingleOrDefault", "Single"),
        ("Sum", "Max"), ("Average", "Min"), ("Count", "Sum"),
        // AsEnumerable keeps the type, so "remove Distinct()" stays a well-typed swap.
        ("Distinct", "AsEnumerable"), ("Reverse", "AsEnumerable"),
    ];

    private static readonly Dictionary<string, List<(string To, MutatorDescriptor Descriptor)>> s_swaps = BuildSwaps();

    public IReadOnlyList<MutatorDescriptor> Descriptors { get; } = [.. s_swaps.Values.SelectMany(l => l).Select(s => s.Descriptor)];

    public IReadOnlyList<SyntaxKind> Kinds { get; } = [SyntaxKind.InvocationExpression];

    public bool RequiresTypeCheck => true;

    public void Mutate(SyntaxNode node, SemanticModel model, List<MutationCandidate> output, CancellationToken cancellationToken)
    {
        var invocation = (InvocationExpressionSyntax)node;
        if (invocation.Expression is not MemberAccessExpressionSyntax access
            || !s_swaps.TryGetValue(access.Name.Identifier.ValueText, out var swaps))
        {
            return;
        }

        if (model.GetSymbolInfo(invocation, cancellationToken).Symbol is not IMethodSymbol method || !IsLinqOperator(method))
        {
            return;
        }

        foreach (var (to, descriptor) in swaps)
        {
            SimpleNameSyntax newName = (access.Name, to) switch
            {
                (_, "AsEnumerable") => IdentifierName(Identifier(to).WithTriviaFrom(access.Name.Identifier)),
                (GenericNameSyntax generic, _) => generic.WithIdentifier(Identifier(to).WithTriviaFrom(generic.Identifier)),
                _ => IdentifierName(Identifier(to).WithTriviaFrom(access.Name.Identifier)),
            };
            InvocationExpressionSyntax replacement = invocation.WithExpression(access.WithName(newName)).WithoutTrivia();
            output.Add(new(invocation, replacement, descriptor.Id, descriptor.Description));
        }
    }

    /// <summary>
    /// True for methods of System.Linq.Enumerable, Queryable or ImmutableArrayExtensions (what a call on an ImmutableArray binds to), including those declared in C# 14
    /// extension blocks (nested inside the static class).
    /// </summary>
    private static bool IsLinqOperator(IMethodSymbol method)
    {
        for (INamedTypeSymbol? type = method.ContainingType; type is not null; type = type.ContainingType)
        {
            if (type.Name is "Enumerable" or "Queryable" or "ImmutableArrayExtensions" && type.ContainingNamespace?.ToDisplayString() == "System.Linq")
            {
                return true;
            }
        }

        return false;
    }

    private static Dictionary<string, List<(string, MutatorDescriptor)>> BuildSwaps()
    {
        var swaps = new Dictionary<string, List<(string, MutatorDescriptor)>>(StringComparer.Ordinal);
        foreach (var (from, to) in s_pairs)
        {
            Add(from, to);
            Add(to, from);
        }

        foreach (var (from, to) in s_oneWay)
        {
            Add(from, to);
        }

        return swaps;

        void Add(string from, string to)
        {
            string description = to == "AsEnumerable" ? $"remove {from}()" : $"{from}() → {to}()";
            string id = to == "AsEnumerable" ? $"linq.remove-{from.ToLowerInvariant()}" : $"linq.{from.ToLowerInvariant()}-to-{to.ToLowerInvariant()}";
            if (!swaps.TryGetValue(from, out var list))
            {
                swaps[from] = list = [];
            }

            list.Add((to, new MutatorDescriptor(id, "linq", description)));
        }
    }
}
