using System.Runtime.CompilerServices;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace MutateNet.CSharp.Mutators.Reactive;

/// <summary>Finds the reactive libraries a project uses: System.Reactive, R3, and the operators ReactiveUI 24 and later bring along.</summary>
internal static class ReactiveTypes
{
    private const string RxOperators = "System.Reactive.Linq.Observable";
    private const string PrimitivesOperators = "ReactiveUI.Primitives.LinqExtensions";

    /// <summary>The static classes that hold operators.</summary>
    private static readonly HashSet<string> s_operators = new(StringComparer.Ordinal)
    {
        RxOperators, "R3.Observable", "R3.ObservableExtensions", PrimitivesOperators, "ReactiveUI.Primitives.Signals.Signal",
    };

    private static readonly ConditionalWeakTable<Compilation, Libraries> s_libraries = [];

    /// <summary>The libraries of the compilation. Looked up once, so that a project without them pays nothing per call.</summary>
    public static Libraries Of(SemanticModel model) => s_libraries.GetValue(model.Compilation, static compilation => new(
        Has(compilation, RxOperators),
        Has(compilation, "R3.Observable"),
        Has(compilation, PrimitivesOperators),
        Has(compilation, "ReactiveUI.IReactiveObject")));

    public static bool IsOperator(IMethodSymbol method)
    {
        // The operators of a C# 14 extension block sit in a type nested in the static class.
        for (INamedTypeSymbol? type = method.ContainingType; type is not null; type = type.ContainingType)
        {
            if (type.ContainingType is null)
            {
                return s_operators.Contains(type.ToDisplayString());
            }
        }

        return false;
    }

    /// <summary>True when the method belongs to <paramref name="space"/> or a namespace inside it.</summary>
    public static bool IsIn(IMethodSymbol method, string space)
    {
        string name = method.ContainingNamespace?.ToDisplayString() ?? "";
        return name == space || (name.StartsWith(space, StringComparison.Ordinal) && name[space.Length] == '.');
    }

    /// <summary>
    /// A call of an operator by its full name, so that it needs no using directive. The stream stays the same node: a source
    /// generator may have an interceptor for it (<see cref="Placement.Interceptors"/>).
    /// </summary>
    public static InvocationExpressionSyntax Call(Libraries libraries, string name, ExpressionSyntax source, string argument) =>
        SyntaxFactory.InvocationExpression(
            SyntaxFactory.ParseExpression($"global::{(libraries.Rx ? RxOperators : PrimitivesOperators)}.{name}"),
            SyntaxFactory.ArgumentList(SyntaxFactory.SeparatedList<ArgumentSyntax>(
                [SyntaxFactory.Argument(source.WithoutTrivia()), SyntaxFactory.Token(SyntaxKind.CommaToken).WithTrailingTrivia(SyntaxFactory.Space), SyntaxFactory.Argument(SyntaxFactory.ParseExpression(argument))])));

    private static bool Has(Compilation compilation, string type) => compilation.GetTypesByMetadataName(type).Length > 0;

    internal sealed record Libraries(bool Rx, bool R3, bool Primitives, bool ReactiveUI)
    {
        public bool Any => Rx || R3 || Primitives;
    }
}
