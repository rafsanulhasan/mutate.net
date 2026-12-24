using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace MutateNet.CSharp.Placement;

/// <summary>The mutants of one field's initializer, whose ids follow each other; a read of the field covers them all.</summary>
internal readonly record struct FieldMutants(int First, int Last);

/// <summary>
/// Finds the static fields whose mutants only the tests that read the field can see, and every place that reads them.
/// </summary>
/// <remarks>
/// <para>
/// A static initializer runs once per process, for whichever test comes first, so the coverage pass says nothing about which tests
/// depend on it, and its mutants would need every test. For a private, read-only field the compiler knows every read. When
/// those are recorded in the coverage pass instead of the initializer, the tests that read the field are the ones to run.
/// </para>
/// <para>
/// That holds only when the initializer does nothing but make the field's value. A field is left out when its initializer calls
/// code outside the <c>System</c> namespaces, when another static initializer or a static constructor reads it, when its type has a static
/// constructor (whose failure any use of the type shows), or when a read cannot be recorded.
/// </para>
/// </remarks>
internal static class StaticFieldReads
{
    /// <summary>The field that a mutated node initializes, when it is private, static and read-only and the node runs with the initializer; otherwise null.</summary>
    public static VariableDeclaratorSyntax? InitializedField(SyntaxNode node)
    {
        SyntaxNode? member = node.Ancestors().FirstOrDefault(a => a is AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax or MemberDeclarationSyntax);
        return member is FieldDeclarationSyntax field
            && field.Modifiers.Any(SyntaxKind.StaticKeyword)
            && field.Modifiers.Any(SyntaxKind.ReadOnlyKeyword)
            && !field.Modifiers.Any(m => m.IsKind(SyntaxKind.PublicKeyword) || m.IsKind(SyntaxKind.InternalKeyword) || m.IsKind(SyntaxKind.ProtectedKeyword))
                ? node.FirstAncestorOrSelf<VariableDeclaratorSyntax>()
                : null;
    }

    /// <summary>
    /// Every expression that reads the field, or null when the tests that depend on it cannot be told from those.
    /// <paramref name="canPlace"/> says whether a tree is one that mutants are placed in.
    /// </summary>
    public static List<ExpressionSyntax>? Find(VariableDeclaratorSyntax declarator, Compilation compilation, Func<SyntaxTree, bool> canPlace, CancellationToken cancellationToken)
    {
        SemanticModel model = compilation.GetSemanticModel(declarator.SyntaxTree);
        if (model.GetDeclaredSymbol(declarator, cancellationToken) is not IFieldSymbol { ContainingType: { } type } field
            || type.StaticConstructors.Any(c => !c.IsImplicitlyDeclared)
            || !OnlyMakesAValue(declarator.Initializer!.Value, model, cancellationToken))
        {
            return null;
        }

        var reads = new List<ExpressionSyntax>();
        foreach (SyntaxReference part in OutermostType(type).DeclaringSyntaxReferences)
        {
            if (!canPlace(part.SyntaxTree))
            {
                return null;
            }

            model = compilation.GetSemanticModel(part.SyntaxTree);
            foreach (IdentifierNameSyntax name in part.GetSyntax(cancellationToken).DescendantNodes().OfType<IdentifierNameSyntax>())
            {
                if (name.Identifier.ValueText != field.Name)
                {
                    continue;
                }

                SymbolInfo symbol = model.GetSymbolInfo(name, cancellationToken);
                if (symbol.Symbol is null && symbol.CandidateSymbols.IsEmpty)
                {
                    continue;
                }

                if (!SymbolEqualityComparer.Default.Equals(symbol.Symbol?.OriginalDefinition, field.OriginalDefinition))
                {
                    continue;
                }

                // Type.Field is read as a whole.
                ExpressionSyntax read = name.Parent is MemberAccessExpressionSyntax access && access.Name == name ? access : name;
                if (!CanRecord(read, model, cancellationToken))
                {
                    return null;
                }

                reads.Add(read);
            }
        }

        return reads;
    }

    private static INamedTypeSymbol OutermostType(INamedTypeSymbol type)
    {
        while (type.ContainingType is { } outer)
        {
            type = outer;
        }

        return type;
    }

    private static bool CanRecord(ExpressionSyntax read, SemanticModel model, CancellationToken cancellationToken) =>
        !PlacementGuards.IsInConstantContext(read)
        && !PlacementGuards.IsInExpressionTree(read, model, cancellationToken)
        && !MutationEngine.IsInStaticInitialization(read)
        // By reference: a call's result has no address.
        && read.Parent is not (RefExpressionSyntax or ArgumentSyntax { RefKindKeyword.RawKind: not 0 })
        && !read.Parent.IsKind(SyntaxKind.AddressOfExpression)
        && read.Ancestors().OfType<StatementSyntax>().FirstOrDefault() is not FixedStatementSyntax
        && model.GetTypeInfo(read, cancellationToken).Type is { IsRefLikeType: false, TypeKind: not (TypeKind.Pointer or TypeKind.FunctionPointer or TypeKind.Dynamic or TypeKind.Error) };

    /// <summary>True when running the initializer changes nothing else: all it calls is in the <c>System</c> namespaces. A lambda runs later, for the tests that read the field.</summary>
    private static bool OnlyMakesAValue(ExpressionSyntax initializer, SemanticModel model, CancellationToken cancellationToken)
    {
        foreach (SyntaxNode node in initializer.DescendantNodesAndSelf(n => n is not AnonymousFunctionExpressionSyntax))
        {
            if (node is AssignmentExpressionSyntax { Parent: not InitializerExpressionSyntax } or AwaitExpressionSyntax or QueryExpressionSyntax
                || node.IsKind(SyntaxKind.PreIncrementExpression) || node.IsKind(SyntaxKind.PreDecrementExpression)
                || node.IsKind(SyntaxKind.PostIncrementExpression) || node.IsKind(SyntaxKind.PostDecrementExpression))
            {
                return false;
            }

            if (node is not ExpressionSyntax || model.GetSymbolInfo(node, cancellationToken).Symbol is not { } symbol)
            {
                continue;
            }

            if (symbol is IMethodSymbol or IPropertySymbol or IEventSymbol && !IsOfSystem(symbol))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsOfSystem(ISymbol symbol)
    {
        if (symbol is IMethodSymbol { MethodKind: MethodKind.BuiltinOperator })
        {
            return true;
        }

        INamespaceSymbol? space = symbol.ContainingNamespace;
        while (space is { IsGlobalNamespace: false, ContainingNamespace.IsGlobalNamespace: false })
        {
            space = space.ContainingNamespace;
        }

        return space?.Name == "System" && !symbol.Locations.Any(l => l.IsInSource);
    }
}
