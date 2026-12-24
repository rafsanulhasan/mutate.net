using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using MutateNet.Core;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace MutateNet.CSharp.Mutators;

/// <summary>
/// Empties object, collection and array initializers (<c>new T { A = 1 }</c> → <c>new T { }</c>) and collection
/// expressions (<c>[1, 2]</c> → <c>[]</c>), and gives an empty collection expression one element
/// (<c>[]</c> → <c>[default]</c>).
/// </summary>
internal sealed class InitializerMutator : IMutator
{
    private static readonly MutatorDescriptor s_object = new("initializer.object-to-empty", "initializer", "new T { A = 1 } → new T { }");
    private static readonly MutatorDescriptor s_collection = new("initializer.collection-to-empty", "initializer", "new T { 1, 2 } → new T { }");
    private static readonly MutatorDescriptor s_array = new("initializer.array-to-empty", "initializer", "new T[] { 1, 2 } → new T[] { }");
    private static readonly MutatorDescriptor s_expressionToEmpty = new("initializer.collection-expression-to-empty", "initializer", "[1, 2] → []");
    private static readonly MutatorDescriptor s_emptyExpressionToDefault = new("initializer.empty-collection-expression-to-default", "initializer", "[] → [default]");

    public IReadOnlyList<MutatorDescriptor> Descriptors { get; } = [s_object, s_collection, s_array, s_expressionToEmpty, s_emptyExpressionToDefault];

    public IReadOnlyList<SyntaxKind> Kinds { get; } =
    [
        SyntaxKind.ObjectCreationExpression, SyntaxKind.ImplicitObjectCreationExpression, SyntaxKind.ArrayCreationExpression,
        SyntaxKind.CollectionExpression,
    ];

    public void Mutate(SyntaxNode node, SemanticModel model, List<MutationCandidate> output, CancellationToken cancellationToken)
    {
        switch (node)
        {
            case ArrayCreationExpressionSyntax array:
                MutateArray(array, output);
                return;
            case CollectionExpressionSyntax collection:
                MutateCollectionExpression(collection, model, output, cancellationToken);
                return;
        }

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

    private static void MutateArray(ArrayCreationExpressionSyntax array, List<MutationCandidate> output)
    {
        // new int[2] { 1, 2 } states its length, which an empty initializer would not match.
        if (array.Initializer is not { Expressions.Count: > 0 }
            || array.Type.RankSpecifiers[0].Sizes[0] is not OmittedArraySizeExpressionSyntax)
        {
            return;
        }

        InitializerExpressionSyntax empty = InitializerExpression(SyntaxKind.ArrayInitializerExpression, SeparatedList<ExpressionSyntax>());
        output.Add(new(array, array.WithInitializer(empty).WithoutTrivia(), s_array.Id, s_array.Description));
    }

    /// <summary>
    /// A collection expression has no type of its own, so the replacement is cast to the type the original converts
    /// to; the conditional that holds both then has that type.
    /// </summary>
    private static void MutateCollectionExpression(CollectionExpressionSyntax collection, SemanticModel model, List<MutationCandidate> output, CancellationToken cancellationToken)
    {
        ITypeSymbol? target = model.GetTypeInfo(collection, cancellationToken).ConvertedType;
        if (target is null or IErrorTypeSymbol || target.IsRefLikeType || !target.CanBeReferencedByName && target is not IArrayTypeSymbol)
        {
            return; // spans live on the stack, and an inferred or unnamed type cannot be written out
        }

        TypeSyntax type = ParseTypeName(target.WithNullableAnnotation(NullableAnnotation.NotAnnotated).ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat));
        if (collection.Elements.Count > 0)
        {
            output.Add(new(collection, CastExpression(type, CollectionExpression()), s_expressionToEmpty.Id, s_expressionToEmpty.Description));
        }
        else if (!IsDictionary(target))
        {
            // A dictionary's Add takes a key and a value, so it cannot be given one element.
            CollectionExpressionSyntax withDefault = CollectionExpression(SingletonSeparatedList<CollectionElementSyntax>(
                ExpressionElement(LiteralExpression(SyntaxKind.DefaultLiteralExpression))));
            output.Add(new(collection, CastExpression(type, withDefault), s_emptyExpressionToDefault.Id, s_emptyExpressionToDefault.Description));
        }
    }

    private static bool IsDictionary(ITypeSymbol type) => IsDictionaryInterface(type) || type.AllInterfaces.Any(IsDictionaryInterface);

    private static bool IsDictionaryInterface(ITypeSymbol type) =>
        type is INamedTypeSymbol { Name: "IDictionary" or "IReadOnlyDictionary", Arity: 2 } && type.ContainingNamespace.ToDisplayString() == "System.Collections.Generic";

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
