using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace MutateNet.CSharp.Mutators.Strong;

/// <summary>Maps the arguments of a call to the parameters they bind to.</summary>
internal static class ArgumentMapping
{
    /// <summary>
    /// The parameter argument <paramref name="index"/> binds to, or null when that is not certain: a positional
    /// argument after a named one, or an argument past the parameters (a params array's elements).
    /// </summary>
    public static IParameterSymbol? Parameter(IMethodSymbol method, SeparatedSyntaxList<ArgumentSyntax> arguments, int index)
    {
        ArgumentSyntax argument = arguments[index];
        if (argument.NameColon is { } name)
        {
            return method.Parameters.FirstOrDefault(p => p.Name == name.Name.Identifier.ValueText);
        }

        for (int i = 0; i < index; i++)
        {
            if (arguments[i].NameColon is not null)
            {
                return null;
            }
        }

        return index < method.Parameters.Length ? method.Parameters[index] : null;
    }

    /// <summary>
    /// True when the node holds a <c>.x</c> or <c>[i]</c> binding of a <c>?.</c> (<c>a?.M(b)</c>): such a node cannot be
    /// bound speculatively on its own.
    /// </summary>
    public static bool HasConditionalBinding(SyntaxNode node) =>
        node.DescendantNodesAndSelf().Any(n => n is MemberBindingExpressionSyntax or ElementBindingExpressionSyntax);
}
