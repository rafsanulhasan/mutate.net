using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using MutateNet.Core;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace MutateNet.CSharp.Mutators.Strong;

/// <summary>
/// Throws a plain <c>Exception</c> instead of a specific one (strong profile): <c>throw new ArgumentException(m)</c> →
/// <c>throw new Exception(m)</c>, keeping a leading string argument as the message. Catches and assertions that
/// check the exception type tell them apart. (Removing a throw is the default <c>statement.remove-throw</c>.)
/// </summary>
internal sealed class ExceptionMutator : IMutator
{
    private static readonly MutatorDescriptor s_toBase = new("exception.to-base", "exception", "throw new XException(m) → throw new Exception(m)") { Profile = MutatorProfile.Strong };

    private static readonly TypeSyntax s_exception = ParseTypeName("global::System.Exception");

    public IReadOnlyList<MutatorDescriptor> Descriptors { get; } = [s_toBase];

    public IReadOnlyList<SyntaxKind> Kinds { get; } = [SyntaxKind.ObjectCreationExpression];

    // The replacement is an Exception where the original is a subtype: a throw takes either.
    public bool RequiresTypeCheck => false;

    public void Mutate(SyntaxNode node, SemanticModel model, List<MutationCandidate> output, CancellationToken cancellationToken)
    {
        var creation = (ObjectCreationExpressionSyntax)node;
        if (creation.Parent is not (ThrowStatementSyntax or ThrowExpressionSyntax)
            || model.GetTypeInfo(creation, cancellationToken).Type is not INamedTypeSymbol type
            || type.ToDisplayString() == "System.Exception"
            || !DerivesFromException(type))
        {
            return;
        }

        ArgumentListSyntax arguments = ArgumentList();
        if (creation.ArgumentList?.Arguments is { Count: > 0 } original
            && original[0] is { NameColon: null } first
            && model.GetTypeInfo(first.Expression, cancellationToken).Type?.SpecialType == SpecialType.System_String)
        {
            arguments = ArgumentList(SingletonSeparatedList(Argument(first.Expression.WithoutTrivia())));
        }

        output.Add(new(creation, ObjectCreationExpression(s_exception).WithArgumentList(arguments), s_toBase.Id, s_toBase.Description));
    }

    private static bool DerivesFromException(INamedTypeSymbol type)
    {
        for (INamedTypeSymbol? current = type.BaseType; current is not null; current = current.BaseType)
        {
            if (current.ToDisplayString() == "System.Exception")
            {
                return true;
            }
        }

        return false;
    }
}
