using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using MutateNet.Core;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace MutateNet.CSharp.Mutators.Store;

/// <summary>
/// Mutates the reducers of a Fluxor store: the action changes nothing, or one member of the state keeps its old value.
/// Reducers write a new state with <c>state with { ... }</c>, a constructor call or an object initializer.
/// </summary>
internal sealed class ReducerMutator : IMutator
{
    private static readonly MutatorDescriptor s_ignore = new("store.reducer.ignore-action", "store", "a reducer returns the state it was given");
    private static readonly MutatorDescriptor s_drop = new("store.reducer.drop-update", "store", "a reducer keeps the old value of one member of the state");

    public IReadOnlyList<MutatorDescriptor> Descriptors { get; } = [s_ignore, s_drop];

    public IReadOnlyList<SyntaxKind> Kinds { get; } =
    [
        SyntaxKind.ReturnStatement, SyntaxKind.ArrowExpressionClause, SyntaxKind.WithExpression, SyntaxKind.ObjectCreationExpression,
        SyntaxKind.ImplicitObjectCreationExpression,
    ];

    public void Mutate(SyntaxNode node, SemanticModel model, List<MutationCandidate> output, CancellationToken cancellationToken)
    {
        if (FluxorTypes.ReducedState(node, model, cancellationToken) is not { } state)
        {
            return;
        }

        switch (node)
        {
            case ReturnStatementSyntax { Expression: { } returned }:
                Ignore(returned);
                break;
            case ArrowExpressionClauseSyntax { Expression: var value }:
                Ignore(value);
                break;
            case WithExpressionSyntax with when IsState(with.Expression):
                SeparatedSyntaxList<ExpressionSyntax> updates = with.Initializer.Expressions;
                if (updates.Count == 1)
                {
                    if (!IsReturned(with, state.Name))
                    {
                        output.Add(new(with, with.Expression.WithoutTrivia(), s_drop.Id, s_drop.Description));
                    }

                    break;
                }

                foreach (ExpressionSyntax update in updates)
                {
                    WithExpressionSyntax shorter = with.WithInitializer(with.Initializer.WithExpressions(updates.Remove(update)));
                    output.Add(new(with, shorter.WithoutTrivia(), s_drop.Id, s_drop.Description));
                }

                break;
            case BaseObjectCreationExpressionSyntax creation
                when SymbolEqualityComparer.Default.Equals(model.GetTypeInfo(creation, cancellationToken).Type, state.Type):
                KeepOldValues(creation, state, model, output, cancellationToken);
                break;
        }

        void Ignore(ExpressionSyntax value)
        {
            if (value is not ThrowExpressionSyntax && !IsState(value) && !HasStateBranch(value, state.Name))
            {
                output.Add(new(value, IdentifierName(state.Name), s_ignore.Id, s_ignore.Description));
            }
        }

        bool IsState(ExpressionSyntax expression) =>
            expression is IdentifierNameSyntax name && name.Identifier.ValueText == state.Name
            && SymbolEqualityComparer.Default.Equals(model.GetSymbolInfo(name, cancellationToken).Symbol, state);
    }

    /// <summary>
    /// True when removing <paramref name="with"/> as a whole (<c>with.remove</c>) would repeat one of the reducer mutants.
    /// </summary>
    public static bool Covers(WithExpressionSyntax with, SemanticModel model, CancellationToken cancellationToken) =>
        with.Expression is IdentifierNameSyntax name
        && (with.Initializer.Expressions.Count == 1 || IsReturned(with, name.Identifier.ValueText))
        && FluxorTypes.ReducedState(with, model, cancellationToken) is { } state
        && SymbolEqualityComparer.Default.Equals(model.GetSymbolInfo(name, cancellationToken).Symbol, state);

    /// <summary>
    /// <c>new State(isLoading: true, items: action.Items)</c> → <c>new State(isLoading: state.IsLoading, items: action.Items)</c>,
    /// for each argument and initializer that has a property of the same name and type to read the old value from.
    /// </summary>
    private static void KeepOldValues(BaseObjectCreationExpressionSyntax creation, IParameterSymbol state, SemanticModel model, List<MutationCandidate> output, CancellationToken cancellationToken)
    {
        var updates = new List<(ExpressionSyntax Value, ExpressionSyntax Old)>();
        int others = 0;
        if (creation.ArgumentList is { Arguments: var arguments } && model.GetSymbolInfo(creation, cancellationToken).Symbol is IMethodSymbol constructor)
        {
            for (int i = 0; i < arguments.Count; i++)
            {
                IParameterSymbol? parameter = arguments[i].NameColon is { Name.Identifier.ValueText: var name }
                    ? constructor.Parameters.FirstOrDefault(p => p.Name == name)
                    : i < constructor.Parameters.Length ? constructor.Parameters[i] : null;
                Add(arguments[i].Expression, parameter?.Name, parameter?.Type);
            }
        }

        foreach (ExpressionSyntax initializer in creation.Initializer?.Expressions ?? [])
        {
            if (initializer is AssignmentExpressionSyntax { Left: IdentifierNameSyntax member, Right: var value })
            {
                Add(value, member.Identifier.ValueText, model.GetTypeInfo(member, cancellationToken).Type);
            }
        }

        // One change to a state that is copied otherwise is the whole action: store.reducer.ignore-action has it.
        if (updates.Count + others > 1 || !IsReturned(creation, state.Name))
        {
            output.AddRange(updates.Select(u => new MutationCandidate(u.Value, u.Old, s_drop.Id, s_drop.Description)));
        }

        void Add(ExpressionSyntax value, string? name, ITypeSymbol? type)
        {
            IPropertySymbol? property = Members(state.Type).OfType<IPropertySymbol>().FirstOrDefault(p =>
                !p.IsStatic && !p.IsIndexer && p.GetMethod is not null && string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)
                && SymbolEqualityComparer.Default.Equals(p.Type, type) && model.IsAccessible(value.SpanStart, p));
            if (property is null)
            {
                others++;
                return;
            }

            // An argument that is the old value already is no update.
            if (value is not MemberAccessExpressionSyntax { Expression: IdentifierNameSyntax { Identifier.ValueText: var owner }, Name.Identifier.ValueText: var read }
                || owner != state.Name || read != property.Name)
            {
                updates.Add((value, MemberAccessExpression(SyntaxKind.SimpleMemberAccessExpression, IdentifierName(state.Name), IdentifierName(property.Name))));
            }
        }
    }

    private static IEnumerable<ISymbol> Members(ITypeSymbol type)
    {
        for (ITypeSymbol? current = type; current is not null; current = current.BaseType)
        {
            foreach (ISymbol member in current.GetMembers())
            {
                yield return member;
            }
        }
    }

    /// <summary>
    /// True when the expression is all the reducer returns, or a branch of <c>condition ? changed : state</c> that is: without
    /// it the reducer would return the state it was given.
    /// </summary>
    private static bool IsReturned(ExpressionSyntax expression, string state)
    {
        SyntaxNode current = expression;
        while (current.Parent is ParenthesizedExpressionSyntax || (current.Parent is ConditionalExpressionSyntax conditional && HasStateBranch(conditional, state)))
        {
            current = current.Parent;
        }

        return current.Parent is ReturnStatementSyntax or ArrowExpressionClauseSyntax;
    }

    /// <summary>True for <c>condition ? changed : state</c> and <c>condition ? state : changed</c>, which <c>conditional.*</c> turns into the state.</summary>
    private static bool HasStateBranch(ExpressionSyntax value, string state) =>
        value is ConditionalExpressionSyntax conditional
        && (conditional.WhenTrue is IdentifierNameSyntax yes && yes.Identifier.ValueText == state
            || conditional.WhenFalse is IdentifierNameSyntax no && no.Identifier.ValueText == state);
}
