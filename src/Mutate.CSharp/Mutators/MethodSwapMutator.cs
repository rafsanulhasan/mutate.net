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
    // Each method and what it becomes; the math table follows Stryker.NET's (trigonometric functions get three each).
    private static readonly (string Group, string Type, (string From, string[] To)[] Swaps)[] s_tables =
    [
        ("string", "System.String",
        [
            ("StartsWith", ["EndsWith"]), ("EndsWith", ["StartsWith"]), ("TrimStart", ["TrimEnd"]), ("TrimEnd", ["TrimStart"]),
            ("ToUpper", ["ToLower"]), ("ToLower", ["ToUpper"]), ("ToUpperInvariant", ["ToLowerInvariant"]),
            ("ToLowerInvariant", ["ToUpperInvariant"]), ("PadLeft", ["PadRight"]), ("PadRight", ["PadLeft"]),
            ("IndexOf", ["LastIndexOf"]), ("LastIndexOf", ["IndexOf"]), ("IndexOfAny", ["LastIndexOfAny"]),
            ("LastIndexOfAny", ["IndexOfAny"]),
        ]),
        ("math", "System.Math",
        [
            ("Floor", ["Ceiling"]), ("Ceiling", ["Floor"]), ("Min", ["Max"]), ("Max", ["Min"]),
            ("MinMagnitude", ["MaxMagnitude"]), ("MaxMagnitude", ["MinMagnitude"]),
            ("Exp", ["Log"]), ("Log", ["Exp", "Pow"]), ("Pow", ["Log"]),
            ("Sin", ["Sinh", "Cos", "Tan"]), ("Cos", ["Cosh", "Sin", "Tan"]), ("Tan", ["Tanh", "Cos", "Sin"]),
            ("Sinh", ["Sin", "Cosh", "Tanh"]), ("Cosh", ["Cos", "Sinh", "Tanh"]), ("Tanh", ["Tan", "Cosh", "Sinh"]),
            ("Asin", ["Asinh", "Acos", "Atan"]), ("Acos", ["Acosh", "Asin", "Atan"]), ("Atan", ["Atanh", "Acos", "Asin"]),
            ("Asinh", ["Asin", "Acosh", "Atanh"]), ("Acosh", ["Acos", "Asinh", "Atanh"]), ("Atanh", ["Atan", "Acosh", "Asinh"]),
            ("BitIncrement", ["BitDecrement"]), ("BitDecrement", ["BitIncrement"]),
            ("ReciprocalEstimate", ["ReciprocalSqrtEstimate"]), ("ReciprocalSqrtEstimate", ["ReciprocalEstimate", "Sqrt"]),
        ]),
        ("math", "System.MathF",
        [
            ("Floor", ["Ceiling"]), ("Ceiling", ["Floor"]), ("Min", ["Max"]), ("Max", ["Min"]),
            ("MinMagnitude", ["MaxMagnitude"]), ("MaxMagnitude", ["MinMagnitude"]),
            ("Exp", ["Log"]), ("Log", ["Exp", "Pow"]), ("Pow", ["Log"]),
            ("Sin", ["Sinh", "Cos", "Tan"]), ("Cos", ["Cosh", "Sin", "Tan"]), ("Tan", ["Tanh", "Cos", "Sin"]),
            ("Sinh", ["Sin", "Cosh", "Tanh"]), ("Cosh", ["Cos", "Sinh", "Tanh"]), ("Tanh", ["Tan", "Cosh", "Sinh"]),
            ("Asin", ["Asinh", "Acos", "Atan"]), ("Acos", ["Acosh", "Asin", "Atan"]), ("Atan", ["Atanh", "Acos", "Asin"]),
            ("Asinh", ["Asin", "Acosh", "Atanh"]), ("Acosh", ["Acos", "Asinh", "Atanh"]), ("Atanh", ["Atan", "Acosh", "Asinh"]),
            ("BitIncrement", ["BitDecrement"]), ("BitDecrement", ["BitIncrement"]),
            ("ReciprocalEstimate", ["ReciprocalSqrtEstimate"]), ("ReciprocalSqrtEstimate", ["ReciprocalEstimate", "Sqrt"]),
        ]),
    ];

    private static readonly Dictionary<(string Type, string Name), (string To, MutatorDescriptor Descriptor)[]> s_swaps = BuildSwaps();

    public IReadOnlyList<MutatorDescriptor> Descriptors { get; } =
        [.. s_swaps.Values.SelectMany(s => s).Select(s => s.Descriptor).DistinctBy(d => d.Id)];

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

        foreach (var (to, descriptor) in swap)
        {
            InvocationExpressionSyntax replacement = invocation
                .WithExpression(access.WithName(IdentifierName(Identifier(to).WithTriviaFrom(name.Identifier))))
                .WithoutTrivia();
            output.Add(new(invocation, replacement, descriptor.Id, descriptor.Description));
        }
    }

    private static Dictionary<(string, string), (string, MutatorDescriptor)[]> BuildSwaps()
    {
        var swaps = new Dictionary<(string, string), (string, MutatorDescriptor)[]>();
        foreach (var (group, type, entries) in s_tables)
        {
            foreach (var (from, targets) in entries)
            {
                swaps[(type, from)] = [.. targets.Select(to => (to, new MutatorDescriptor(
                    $"{group}.{from.ToLowerInvariant()}-to-{to.ToLowerInvariant()}", group, $"{from}() → {to}()")))];
            }
        }

        return swaps;
    }
}
