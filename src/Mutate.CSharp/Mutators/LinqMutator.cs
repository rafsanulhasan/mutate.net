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
        ("OrderBy", "OrderByDescending"), ("ThenBy", "ThenByDescending"),
        ("Skip", "Take"), ("SkipWhile", "TakeWhile"), ("SkipLast", "TakeLast"),
        ("Min", "Max"), ("MinBy", "MaxBy"),
        ("Union", "Intersect"), ("Prepend", "Append"),
    ];

    private static readonly Dictionary<string, (string To, MutatorDescriptor Descriptor)> s_swaps = BuildSwaps();

    public IReadOnlyList<MutatorDescriptor> Descriptors { get; } = [.. s_swaps.Values.Select(s => s.Descriptor)];

    public IReadOnlyList<SyntaxKind> Kinds { get; } = [SyntaxKind.InvocationExpression];

    public bool RequiresTypeCheck => true;

    public void Mutate(SyntaxNode node, SemanticModel model, List<MutationCandidate> output, CancellationToken cancellationToken)
    {
        var invocation = (InvocationExpressionSyntax)node;
        if (invocation.Expression is not MemberAccessExpressionSyntax access
            || !s_swaps.TryGetValue(access.Name.Identifier.ValueText, out var swap))
        {
            return;
        }

        if (model.GetSymbolInfo(invocation, cancellationToken).Symbol is not IMethodSymbol method)
        {
            return;
        }

        if (!IsLinqOperator(method))
        {
            return;
        }

        SimpleNameSyntax newName = access.Name switch
        {
            GenericNameSyntax generic => generic.WithIdentifier(Identifier(swap.To).WithTriviaFrom(generic.Identifier)),
            _ => IdentifierName(Identifier(swap.To).WithTriviaFrom(access.Name.Identifier)),
        };
        InvocationExpressionSyntax replacement = invocation.WithExpression(access.WithName(newName)).WithoutTrivia();
        output.Add(new(invocation, replacement, swap.Descriptor.Id, swap.Descriptor.Description));
    }

    /// <summary>
    /// True for methods of System.Linq.Enumerable or Queryable, including those declared in C# 14
    /// extension blocks (nested inside the static class).
    /// </summary>
    private static bool IsLinqOperator(IMethodSymbol method)
    {
        for (INamedTypeSymbol? type = (method.ReducedFrom ?? method).ContainingType; type is not null; type = type.ContainingType)
        {
            if (type.Name is "Enumerable" or "Queryable" && type.ContainingNamespace?.ToDisplayString() == "System.Linq")
            {
                return true;
            }
        }

        return false;
    }

    private static Dictionary<string, (string, MutatorDescriptor)> BuildSwaps()
    {
        var swaps = new Dictionary<string, (string, MutatorDescriptor)>(StringComparer.Ordinal);
        foreach (var (from, to) in s_pairs)
        {
            Add(from, to);
            Add(to, from);
        }

        return swaps;

        void Add(string from, string to) =>
            swaps[from] = (to, new MutatorDescriptor(
                $"linq.{from.ToLowerInvariant()}-to-{to.ToLowerInvariant()}", "linq", $"{from}() → {to}()"));
    }
}
