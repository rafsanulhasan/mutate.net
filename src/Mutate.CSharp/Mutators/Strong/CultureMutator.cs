using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using MutateNet.Core;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace MutateNet.CSharp.Mutators.Strong;

/// <summary>
/// Culture and format-provider mutants (strong profile): <c>CultureInfo.InvariantCulture</c> ↔ <c>CultureInfo.CurrentCulture</c>
/// (and the <c>NumberFormatInfo</c> and <c>DateTimeFormatInfo</c> equivalents), and dropping an <c>IFormatProvider</c>
/// argument when an overload without it exists (<c>x.ToString("N2", c)</c> → <c>x.ToString("N2")</c>).
/// </summary>
internal sealed class CultureMutator : IMutator
{
    private static readonly MutatorDescriptor s_toCurrent = new("culture.invariant-to-current", "culture", "CultureInfo.InvariantCulture → CultureInfo.CurrentCulture") { Profile = MutatorProfile.Strong };
    private static readonly MutatorDescriptor s_toInvariant = new("culture.current-to-invariant", "culture", "CultureInfo.CurrentCulture → CultureInfo.InvariantCulture") { Profile = MutatorProfile.Strong };
    private static readonly MutatorDescriptor s_removeProvider = new("culture.remove-provider", "culture", "drop an IFormatProvider argument: x.ToString(c) → x.ToString()") { Profile = MutatorProfile.Strong };

    private static readonly Dictionary<(string Type, string Member), (string To, MutatorDescriptor Descriptor)> s_swaps = new()
    {
        [("System.Globalization.CultureInfo", "InvariantCulture")] = ("CurrentCulture", s_toCurrent),
        [("System.Globalization.CultureInfo", "CurrentCulture")] = ("InvariantCulture", s_toInvariant),
        [("System.Globalization.CultureInfo", "CurrentUICulture")] = ("InvariantCulture", s_toInvariant),
        [("System.Globalization.NumberFormatInfo", "InvariantInfo")] = ("CurrentInfo", s_toCurrent),
        [("System.Globalization.NumberFormatInfo", "CurrentInfo")] = ("InvariantInfo", s_toInvariant),
        [("System.Globalization.DateTimeFormatInfo", "InvariantInfo")] = ("CurrentInfo", s_toCurrent),
        [("System.Globalization.DateTimeFormatInfo", "CurrentInfo")] = ("InvariantInfo", s_toInvariant),
    };

    public IReadOnlyList<MutatorDescriptor> Descriptors { get; } = [s_toCurrent, s_toInvariant, s_removeProvider];

    public IReadOnlyList<SyntaxKind> Kinds { get; } = [SyntaxKind.SimpleMemberAccessExpression, SyntaxKind.InvocationExpression];

    public bool RequiresTypeCheck => true;

    public void Mutate(SyntaxNode node, SemanticModel model, List<MutationCandidate> output, CancellationToken cancellationToken)
    {
        if (node is MemberAccessExpressionSyntax access)
        {
            if (model.GetSymbolInfo(access, cancellationToken).Symbol is IPropertySymbol { IsStatic: true } property
                && s_swaps.TryGetValue((property.ContainingType.ToDisplayString(), property.Name), out var swap))
            {
                output.Add(new(access, access.WithName(IdentifierName(swap.To)).WithoutTrivia(), swap.Descriptor.Id, swap.Descriptor.Description));
            }

            return;
        }

        var invocation = (InvocationExpressionSyntax)node;
        if (invocation.ArgumentList.Arguments.Count == 0
            || ArgumentMapping.HasConditionalBinding(invocation)
            || model.GetSymbolInfo(invocation, cancellationToken).Symbol is not IMethodSymbol method)
        {
            return;
        }

        INamedTypeSymbol? formatProvider = model.Compilation.GetTypeByMetadataName("System.IFormatProvider");
        SeparatedSyntaxList<ArgumentSyntax> arguments = invocation.ArgumentList.Arguments;
        for (int i = 0; i < arguments.Count; i++)
        {
            if (ArgumentMapping.Parameter(method, arguments, i) is not { IsParams: false } parameter
                || !IsFormatProvider(parameter.Type, formatProvider))
            {
                continue;
            }

            // Keep only removals that still bind: the type check then requires the same result type.
            InvocationExpressionSyntax replacement = invocation.WithArgumentList(invocation.ArgumentList.WithArguments(arguments.RemoveAt(i))).WithoutTrivia();
            if (model.GetSpeculativeSymbolInfo(invocation.SpanStart, replacement, SpeculativeBindingOption.BindAsExpression).Symbol is IMethodSymbol)
            {
                output.Add(new(invocation, replacement, s_removeProvider.Id, s_removeProvider.Description));
            }
        }
    }

    internal static bool IsFormatProvider(ITypeSymbol type, INamedTypeSymbol? formatProvider) =>
        formatProvider is not null
        && (SymbolEqualityComparer.Default.Equals(type, formatProvider)
            || type.AllInterfaces.Any(i => SymbolEqualityComparer.Default.Equals(i, formatProvider)));
}
