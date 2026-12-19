using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using MutateNet.Core;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace MutateNet.CSharp.Mutators;

/// <summary>Empties object and collection initializers: <c>new T { A = 1 }</c> → <c>new T { }</c>.</summary>
internal sealed class InitializerMutator : IMutator
{
    private static readonly MutatorDescriptor s_object = new("initializer.object-to-empty", "initializer", "new T { A = 1 } → new T { }");
    private static readonly MutatorDescriptor s_collection = new("initializer.collection-to-empty", "initializer", "new T { 1, 2 } → new T { }");

    public IReadOnlyList<MutatorDescriptor> Descriptors { get; } = [s_object, s_collection];

    public IReadOnlyList<SyntaxKind> Kinds { get; } = [SyntaxKind.ObjectCreationExpression, SyntaxKind.ImplicitObjectCreationExpression];

    public bool RequiresTypeCheck => false;

    public void Mutate(SyntaxNode node, SemanticModel model, List<MutationCandidate> output, CancellationToken cancellationToken)
    {
        var creation = (BaseObjectCreationExpressionSyntax)node;
        if (creation.Initializer is not { Expressions.Count: > 0 } initializer)
        {
            return;
        }

        MutatorDescriptor? descriptor = initializer.Kind() switch
        {
            SyntaxKind.ObjectInitializerExpression => s_object,
            SyntaxKind.CollectionInitializerExpression => s_collection,
            _ => null,
        };

        if (descriptor is not null && !HasRequiredMembers(model.GetTypeInfo(creation, cancellationToken).Type))
        {
            InitializerExpressionSyntax empty = InitializerExpression(initializer.Kind(), SeparatedList<ExpressionSyntax>());
            output.Add(new(node, creation.WithInitializer(empty).WithoutTrivia(), descriptor.Id, descriptor.Description));
        }
    }

    /// <summary>Required members must be set in the initializer, so it cannot be emptied.</summary>
    private static bool HasRequiredMembers(ITypeSymbol? type)
    {
        for (ITypeSymbol? current = type; current is not null; current = current.BaseType)
        {
            if (current.GetMembers().Any(m => m is IPropertySymbol { IsRequired: true } or IFieldSymbol { IsRequired: true }))
            {
                return true;
            }
        }

        return false;
    }
}
