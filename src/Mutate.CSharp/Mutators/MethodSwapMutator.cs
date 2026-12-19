using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using MutateNet.Core;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace MutateNet.CSharp.Mutators;

/// <summary>
/// Swaps string methods (<c>StartsWith</c> ↔ <c>EndsWith</c>, <c>ToUpper</c> ↔ <c>ToLower</c>, ...) and Math methods
/// (<c>Floor</c> ↔ <c>Ceiling</c>, <c>Min</c> ↔ <c>Max</c>, ...) with their opposite.
/// </summary>
internal sealed class MethodSwapMutator : IMutator
{
    private static readonly (string Group, string Type, (string From, string To)[] Pairs)[] s_tables =
    [
        ("string", "System.String",
        [
            ("StartsWith", "EndsWith"), ("TrimStart", "TrimEnd"), ("ToUpper", "ToLower"),
            ("ToUpperInvariant", "ToLowerInvariant"), ("PadLeft", "PadRight"), ("IndexOf", "LastIndexOf"),
            ("IndexOfAny", "LastIndexOfAny"),
        ]),
        ("math", "System.Math",
        [
            ("Floor", "Ceiling"), ("Min", "Max"), ("Sin", "Cos"), ("Sinh", "Cosh"), ("Asin", "Acos"),
            ("Exp", "Log"), ("MinMagnitude", "MaxMagnitude"),
        ]),
        ("math", "System.MathF",
        [
            ("Floor", "Ceiling"), ("Min", "Max"), ("Sin", "Cos"), ("Sinh", "Cosh"), ("Asin", "Acos"),
            ("Exp", "Log"), ("MinMagnitude", "MaxMagnitude"),
        ]),
    ];

    private static readonly Dictionary<(string Type, string Name), (string To, MutatorDescriptor Descriptor)> s_swaps = BuildSwaps();

    public IReadOnlyList<MutatorDescriptor> Descriptors { get; } =
        [.. s_swaps.Values.Select(s => s.Descriptor).DistinctBy(d => d.Id)];

    public IReadOnlyList<SyntaxKind> Kinds { get; } = [SyntaxKind.InvocationExpression];

    public bool RequiresTypeCheck => true;

    public void Mutate(SyntaxNode node, SemanticModel model, List<MutationCandidate> output, CancellationToken cancellationToken)
    {
        var invocation = (InvocationExpressionSyntax)node;
        if (invocation.Expression is not MemberAccessExpressionSyntax { Name: IdentifierNameSyntax name } access
            || model.GetSymbolInfo(invocation, cancellationToken).Symbol is not IMethodSymbol method
            || !s_swaps.TryGetValue(($"{method.ContainingType.ContainingNamespace?.ToDisplayString()}.{method.ContainingType.MetadataName}", name.Identifier.ValueText), out var swap))
        {
            return;
        }

        InvocationExpressionSyntax replacement = invocation
            .WithExpression(access.WithName(IdentifierName(Identifier(swap.To).WithTriviaFrom(name.Identifier))))
            .WithoutTrivia();
        output.Add(new(invocation, replacement, swap.Descriptor.Id, swap.Descriptor.Description));
    }

    private static Dictionary<(string, string), (string, MutatorDescriptor)> BuildSwaps()
    {
        var swaps = new Dictionary<(string, string), (string, MutatorDescriptor)>();
        foreach (var (group, type, pairs) in s_tables)
        {
            foreach (var (from, to) in pairs)
            {
                Add(group, type, from, to);
                Add(group, type, to, from);
            }
        }

        return swaps;

        void Add(string group, string type, string from, string to) =>
            swaps[(type, from)] = (to, new MutatorDescriptor(
                $"{group}.{from.ToLowerInvariant()}-to-{to.ToLowerInvariant()}", group, $"{from}() → {to}()"));
    }
}
