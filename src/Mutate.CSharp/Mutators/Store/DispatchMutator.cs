using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using MutateNet.Core;
using MutateNet.CSharp.Mutators.Blazor;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace MutateNet.CSharp.Mutators.Store;

/// <summary>
/// Mutates what happens around the reducers of a Fluxor store: actions that are not dispatched or dispatched twice, effects
/// that do nothing, and middleware that lets every action or none through. Statements such as
/// <c>dispatcher.Dispatch(action);</c> are left to the statement mutators, which remove them.
/// </summary>
internal sealed class DispatchMutator : IMutator
{
    /// <summary>The id of the mutant that is placed by taking the receiver away (<see cref="Placement.MutationShape.SkipCall"/>).</summary>
    public const string SkipId = "store.dispatch.skip";

    private static readonly MutatorDescriptor s_skip = new(SkipId, "store", "do not dispatch: () => dispatcher.Dispatch(action) → () => { }");
    private static readonly MutatorDescriptor s_twice = new("store.dispatch.twice", "store", "dispatch an action two times") { Profile = MutatorProfile.Strong };
    private static readonly MutatorDescriptor s_effect = new("store.effect.ignore-action", "store", "an effect does nothing: => api.LoadAsync() → => Task.CompletedTask");
    private static readonly MutatorDescriptor s_allow = new("store.middleware.allow-action", "store", "MayDispatchAction returns true");
    private static readonly MutatorDescriptor s_block = new("store.middleware.block-action", "store", "MayDispatchAction returns false");

    public IReadOnlyList<MutatorDescriptor> Descriptors { get; } = [s_skip, s_twice, s_effect, s_allow, s_block];

    public IReadOnlyList<SyntaxKind> Kinds { get; } =
        [SyntaxKind.InvocationExpression, SyntaxKind.ExpressionStatement, SyntaxKind.ReturnStatement, SyntaxKind.ArrowExpressionClause];

    public void Mutate(SyntaxNode node, SemanticModel model, List<MutationCandidate> output, CancellationToken cancellationToken)
    {
        switch (node)
        {
            case InvocationExpressionSyntax { Parent: ArrowExpressionClauseSyntax or AnonymousFunctionExpressionSyntax } invocation
                when FluxorTypes.IsDispatch(invocation, model, cancellationToken):
                output.Add(new(invocation, LiteralExpression(SyntaxKind.NullLiteralExpression), s_skip.Id, s_skip.Description) { Shown = "{ }" });
                break;

            case ExpressionStatementSyntax { Expression: InvocationExpressionSyntax invocation } statement when FluxorTypes.IsDispatch(invocation, model, cancellationToken):
                output.Add(new(statement, Block(statement.WithoutTrivia(), statement.WithoutTrivia()), s_twice.Id, s_twice.Description));
                break;

            case ReturnStatementSyntax { Expression: { } returned } when FluxorTypes.Owner(node) is { } method:
                Result(method, returned);
                break;

            case ArrowExpressionClauseSyntax { Parent: MethodDeclarationSyntax method, Expression: var value }:
                Result(method, value);
                break;
        }

        void Result(MethodDeclarationSyntax method, ExpressionSyntax value)
        {
            if (FluxorTypes.IsEffect(method, model, cancellationToken))
            {
                IgnoreAction(value, model, output, cancellationToken);
            }
            else if (value is not LiteralExpressionSyntax && FluxorTypes.IsMayDispatchAction(method, model, cancellationToken)) // bool.* flips a literal
            {
                // base.MayDispatchAction(action) is always true in Middleware.
                if (value is not InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Expression: BaseExpressionSyntax } })
                {
                    output.Add(new(value, LiteralExpression(SyntaxKind.TrueLiteralExpression), s_allow.Id, s_allow.Description));
                }

                output.Add(new(value, LiteralExpression(SyntaxKind.FalseLiteralExpression), s_block.Id, s_block.Description));
            }
        }
    }

    /// <summary>The task an effect returns, or the one its expression body awaits. A block body is emptied by <c>block.remove</c>.</summary>
    private static void IgnoreAction(ExpressionSyntax value, SemanticModel model, List<MutationCandidate> output, CancellationToken cancellationToken)
    {
        ExpressionSyntax task = value is AwaitExpressionSyntax { Parent: ArrowExpressionClauseSyntax } awaited ? awaited.Expression : value;
        if (task is not MemberAccessExpressionSyntax { Name.Identifier.ValueText: "CompletedTask" }
            && model.GetTypeInfo(task, cancellationToken).Type is INamedTypeSymbol { Name: "Task" } type
            && type.ContainingNamespace.ToDisplayString() == "System.Threading.Tasks")
        {
            output.Add(new(task, BlazorTypes.CompletedTask, s_effect.Id, s_effect.Description));
        }
    }
}
