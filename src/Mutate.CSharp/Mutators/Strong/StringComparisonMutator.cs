using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using MutateNet.Core;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace MutateNet.CSharp.Mutators.Strong;

/// <summary>
/// Swaps <c>StringComparison</c> values and <c>StringComparer</c> instances (strong profile): case sensitivity
/// (<c>Ordinal</c> ↔ <c>OrdinalIgnoreCase</c>) and culture (<c>CurrentCulture</c> ↔ <c>InvariantCulture</c>).
/// </summary>
internal sealed class StringComparisonMutator : IMutator
{
    private static readonly MutatorDescriptor s_ignoreCase = new("comparison.ignore-case", "comparison", "StringComparison.Ordinal → OrdinalIgnoreCase (and every case-sensitive comparison)") { Profile = MutatorProfile.Strong };
    private static readonly MutatorDescriptor s_matchCase = new("comparison.match-case", "comparison", "StringComparison.OrdinalIgnoreCase → Ordinal (and every case-insensitive comparison)") { Profile = MutatorProfile.Strong };
    private static readonly MutatorDescriptor s_culture = new("comparison.culture-swap", "comparison", "StringComparison.CurrentCulture ↔ InvariantCulture (with or without IgnoreCase)") { Profile = MutatorProfile.Strong };

    private static readonly Dictionary<string, (string To, MutatorDescriptor Descriptor)[]> s_swaps = new(StringComparer.Ordinal)
    {
        ["Ordinal"] = [("OrdinalIgnoreCase", s_ignoreCase)],
        ["OrdinalIgnoreCase"] = [("Ordinal", s_matchCase)],
        ["CurrentCulture"] = [("CurrentCultureIgnoreCase", s_ignoreCase), ("InvariantCulture", s_culture)],
        ["CurrentCultureIgnoreCase"] = [("CurrentCulture", s_matchCase), ("InvariantCultureIgnoreCase", s_culture)],
        ["InvariantCulture"] = [("InvariantCultureIgnoreCase", s_ignoreCase), ("CurrentCulture", s_culture)],
        ["InvariantCultureIgnoreCase"] = [("InvariantCulture", s_matchCase), ("CurrentCultureIgnoreCase", s_culture)],
    };

    public IReadOnlyList<MutatorDescriptor> Descriptors { get; } = [s_ignoreCase, s_matchCase, s_culture];

    public IReadOnlyList<SyntaxKind> Kinds { get; } = [SyntaxKind.SimpleMemberAccessExpression];

    public bool RequiresTypeCheck => true;

    public void Mutate(SyntaxNode node, SemanticModel model, List<MutationCandidate> output, CancellationToken cancellationToken)
    {
        var access = (MemberAccessExpressionSyntax)node;
        if (!s_swaps.TryGetValue(access.Name.Identifier.ValueText, out var swaps))
        {
            return;
        }

        string? type = model.GetSymbolInfo(access, cancellationToken).Symbol switch
        {
            IFieldSymbol { IsStatic: true } field => field.ContainingType.ToDisplayString(),
            IPropertySymbol { IsStatic: true } property => property.ContainingType.ToDisplayString(),
            _ => null,
        };

        if (type is not ("System.StringComparison" or "System.StringComparer"))
        {
            return;
        }

        foreach (var (to, descriptor) in swaps)
        {
            output.Add(new(access, access.WithName(IdentifierName(to)).WithoutTrivia(), descriptor.Id, descriptor.Description));
        }
    }
}
