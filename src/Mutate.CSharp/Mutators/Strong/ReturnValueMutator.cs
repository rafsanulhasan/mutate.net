using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using MutateNet.Core;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace MutateNet.CSharp.Mutators.Strong;

/// <summary>
/// Replaces a returned value with the plainest value of its type (strong profile): <c>""</c> for strings, an empty
/// array or list for collections, and <c>default(T)</c> (0, false, null) for value types, nullable types and type
/// parameters. Covers <c>return x;</c> and expression bodies (<c>=&gt; x</c>) of methods, local functions, properties
/// and indexers. Literals, which other mutators cover, and values that are already the plain one are skipped.
/// </summary>
internal sealed class ReturnValueMutator : IMutator
{
    private static readonly MutatorDescriptor s_default = new("return.default", "return", "return x → return default(T) (0, false, null)") { Profile = MutatorProfile.Strong };
    private static readonly MutatorDescriptor s_emptyString = new("return.empty-string", "return", "return s → return \"\"") { Profile = MutatorProfile.Strong };
    private static readonly MutatorDescriptor s_emptyCollection = new("return.empty-collection", "return", "return xs → return an empty array or collection") { Profile = MutatorProfile.Strong };

    private static readonly HashSet<string> s_arrayInterfaces =
    [
        "System.Collections.Generic.IEnumerable<T>", "System.Collections.Generic.IReadOnlyList<T>", "System.Collections.Generic.IReadOnlyCollection<T>",
        "System.Collections.Generic.ICollection<T>", "System.Collections.Generic.IList<T>",
    ];

    public IReadOnlyList<MutatorDescriptor> Descriptors { get; } = [s_default, s_emptyString, s_emptyCollection];

    public IReadOnlyList<SyntaxKind> Kinds { get; } = [SyntaxKind.ReturnStatement, SyntaxKind.ArrowExpressionClause];

    public bool RequiresTypeCheck => true;

    public void Mutate(SyntaxNode node, SemanticModel model, List<MutationCandidate> output, CancellationToken cancellationToken)
    {
        ExpressionSyntax? value = node switch
        {
            ReturnStatementSyntax { Expression: { } expression } when IsInMember(node) => expression,
            ArrowExpressionClauseSyntax arrow when ReturnsValue(arrow, model, cancellationToken) => arrow.Expression,
            _ => null,
        };

        if (value is null or RefExpressionSyntax or LiteralExpressionSyntax or DefaultExpressionSyntax or ThrowExpressionSyntax
            or CollectionExpressionSyntax || IsEmptyAlready(value) || Assigns(value)
            || model.GetTypeInfo(value, cancellationToken).Type is not { } type || type is IErrorTypeSymbol || ContainsUnnamable(type))
        {
            return;
        }

        if (type.SpecialType == SpecialType.System_String)
        {
            if (value is InterpolatedStringExpressionSyntax
                && model.GetTypeInfo(value, cancellationToken).ConvertedType is not { SpecialType: SpecialType.System_String or SpecialType.System_Object })
            {
                return; // a FormattableString: "" is none
            }

            output.Add(new(value, LiteralExpression(SyntaxKind.StringLiteralExpression, Literal("")), s_emptyString.Id, s_emptyString.Description));
            return;
        }

        if (EmptyCollection(type) is { } empty)
        {
            output.Add(new(value, empty, s_emptyCollection.Id, s_emptyCollection.Description));
            return;
        }

        if (type.IsValueType || type is ITypeParameterSymbol || type.NullableAnnotation == NullableAnnotation.Annotated
            || model.GetTypeInfo(value, cancellationToken).ConvertedType?.NullableAnnotation == NullableAnnotation.Annotated)
        {
            output.Add(new(value, DefaultExpression(TypeName(type)), s_default.Id, s_default.Description));
        }
    }

    /// <summary>A return in a method, accessor or local function, not in a lambda (whose return type is inferred).</summary>
    private static bool IsInMember(SyntaxNode node)
    {
        for (SyntaxNode? current = node.Parent; current is not null; current = current.Parent)
        {
            switch (current)
            {
                case AnonymousFunctionExpressionSyntax:
                    return false;
                case BaseMethodDeclarationSyntax or AccessorDeclarationSyntax or LocalFunctionStatementSyntax:
                    return true;
            }
        }

        return false;
    }

    /// <summary>True when the expression body is the member's result, not a statement (<c>void M() =&gt; x = 1;</c>).</summary>
    private static bool ReturnsValue(ArrowExpressionClauseSyntax arrow, SemanticModel model, CancellationToken cancellationToken) => arrow.Parent switch
    {
        PropertyDeclarationSyntax or IndexerDeclarationSyntax => true,
        AccessorDeclarationSyntax accessor => accessor.IsKind(SyntaxKind.GetAccessorDeclaration),
        MethodDeclarationSyntax or LocalFunctionStatementSyntax or OperatorDeclarationSyntax or ConversionOperatorDeclarationSyntax =>
            model.GetDeclaredSymbol(arrow.Parent, cancellationToken) is IMethodSymbol method && !method.ReturnsVoid && !method.ReturnsByRef
                && !method.ReturnsByRefReadonly
                && !(method.IsAsync && method.ReturnType is INamedTypeSymbol { IsGenericType: false }),
        _ => false,
    };

    /// <summary>
    /// True when the value assigns something (an out argument, an assignment): code after the return, or the caller
    /// through an out parameter, may rely on it being assigned.
    /// </summary>
    private static bool Assigns(ExpressionSyntax value) =>
        value.DescendantNodesAndSelf(n => n is not AnonymousFunctionExpressionSyntax)
            .Any(n => n is AssignmentExpressionSyntax || n is ArgumentSyntax argument && argument.RefKindKeyword.IsKind(SyntaxKind.OutKeyword));

    private static bool IsEmptyAlready(ExpressionSyntax value) => value switch
    {
        MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Empty" } => true, // string.Empty, ImmutableArray<T>.Empty
        InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Name: GenericNameSyntax { Identifier.ValueText: "Empty" } } } => true,
        BaseObjectCreationExpressionSyntax { ArgumentList: null or { Arguments.Count: 0 }, Initializer: null } => true,
        _ => false,
    };

    /// <summary>An empty value of a collection type: an array, an interface an array implements, or a concrete generic collection.</summary>
    private static ExpressionSyntax? EmptyCollection(ITypeSymbol type)
    {
        if (type is IArrayTypeSymbol { Rank: 1 } array)
        {
            return ArrayEmpty(array.ElementType);
        }

        if (type is not INamedTypeSymbol { IsGenericType: true } named)
        {
            return null;
        }

        if (named.TypeKind == TypeKind.Interface && s_arrayInterfaces.Contains(named.OriginalDefinition.ToDisplayString()))
        {
            return CastExpression(TypeName(named), ArrayEmpty(named.TypeArguments[0]));
        }

        string? ns = named.ContainingNamespace?.ToDisplayString();
        if (named.TypeKind == TypeKind.Class && !named.IsAbstract
            && ns is "System.Collections.Generic" or "System.Collections.ObjectModel" or "System.Collections.Concurrent"
            && named.AllInterfaces.Any(i => i.SpecialType == SpecialType.System_Collections_IEnumerable)
            && named.InstanceConstructors.Any(c => c.Parameters.Length == 0 && c.DeclaredAccessibility == Accessibility.Public))
        {
            // new T?() does not compile: the annotation stays on the declared type.
            return ObjectCreationExpression(TypeName(named.WithNullableAnnotation(NullableAnnotation.NotAnnotated))).WithArgumentList(ArgumentList());
        }

        return null;
    }

    private static InvocationExpressionSyntax ArrayEmpty(ITypeSymbol element) =>
        InvocationExpression(MemberAccessExpression(
            SyntaxKind.SimpleMemberAccessExpression,
            ParseName("global::System.Array"),
            GenericName(Identifier("Empty"), TypeArgumentList(SingletonSeparatedList(TypeName(element))))));

    private static TypeSyntax TypeName(ITypeSymbol type) => ParseTypeName(type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat
        .AddMiscellaneousOptions(SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier)));

    /// <summary>True for types that cannot be written in source: anonymous types, pointers and anything built from them.</summary>
    private static bool ContainsUnnamable(ITypeSymbol type) => type switch
    {
        { IsAnonymousType: true } => true,
        IPointerTypeSymbol or IFunctionPointerTypeSymbol or IDynamicTypeSymbol => true,
        IArrayTypeSymbol array => ContainsUnnamable(array.ElementType),
        INamedTypeSymbol named => named.TypeArguments.Any(ContainsUnnamable) || named.IsTupleType && named.TupleElements.Any(e => ContainsUnnamable(e.Type)),
        _ => false,
    };
}
