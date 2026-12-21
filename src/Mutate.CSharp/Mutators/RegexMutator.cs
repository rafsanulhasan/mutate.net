using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;
using MutateNet.Core;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace MutateNet.CSharp.Mutators;

/// <summary>
/// Mutates the pattern of a regular expression: a string literal passed as the <c>pattern</c> of a
/// <see cref="Regex"/> constructor or static method (<c>new Regex("^a+$")</c>, <c>Regex.IsMatch(s, @"\d+")</c>).
/// See <see cref="RegexPatternMutations"/> for the changes.
/// </summary>
internal sealed class RegexMutator : IMutator
{
    public IReadOnlyList<MutatorDescriptor> Descriptors => RegexPatternMutations.Descriptors;

    public IReadOnlyList<SyntaxKind> Kinds { get; } = [SyntaxKind.StringLiteralExpression];

    public bool RequiresTypeCheck => false;

    public void Mutate(SyntaxNode node, SemanticModel model, List<MutationCandidate> output, CancellationToken cancellationToken)
    {
        var literal = (LiteralExpressionSyntax)node;
        if (literal.Parent is not ArgumentSyntax { Parent: ArgumentListSyntax { Parent: InvocationExpressionSyntax or BaseObjectCreationExpressionSyntax } } argument
            || model.GetOperation(argument, cancellationToken) is not IArgumentOperation { Parameter: { Name: "pattern" } parameter } operation
            || !IsRegex(parameter.ContainingType)
            || operation.Parent is not { } call)
        {
            return;
        }

        RegexOptions options = RegexOptions.None;
        foreach (IArgumentOperation other in call.ChildOperations.OfType<IArgumentOperation>())
        {
            if (other.Parameter?.Name == "options")
            {
                if (other.Value.ConstantValue is not { HasValue: true, Value: int value })
                {
                    if (other.ArgumentKind == ArgumentKind.Explicit)
                    {
                        return; // options only known at run time, possibly free-spacing
                    }

                    continue;
                }

                options = (RegexOptions)value;
            }
        }

        bool verbatim = literal.Token.Text.StartsWith('@');
        foreach (RegexPatternMutations.Mutation mutation in RegexPatternMutations.Mutate(literal.Token.ValueText, options))
        {
            SyntaxToken token = verbatim
                ? Literal("@\"" + mutation.Pattern.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"", mutation.Pattern)
                : Literal(mutation.Pattern);
            output.Add(new(node, LiteralExpression(SyntaxKind.StringLiteralExpression, token), mutation.Descriptor.Id, mutation.Description));
        }
    }

    private static bool IsRegex(INamedTypeSymbol? type) =>
        type is { Name: "Regex" } && type.ContainingNamespace?.ToDisplayString() == "System.Text.RegularExpressions";
}
