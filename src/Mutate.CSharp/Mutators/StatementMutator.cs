using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using MutateNet.Core;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace MutateNet.CSharp.Mutators;

/// <summary>
/// Removes statements (calls, assignments, increments, awaits, <c>return;</c>, <c>throw</c>, <c>break</c>,
/// <c>continue</c>, <c>yield return</c>, <c>yield break</c>, <c>goto</c>) and swaps <c>break</c> and <c>continue</c> inside loops.
/// </summary>
internal sealed class StatementMutator : IMutator
{
    private static readonly MutatorDescriptor s_removeVoidCall = new("statement.remove-void-call", "statement", "remove a call to a void method");
    private static readonly MutatorDescriptor s_removeExpression = new("statement.remove-expression", "statement", "remove an assignment, increment, await or call whose value is unused");
    private static readonly MutatorDescriptor s_removeReturn = new("statement.remove-return", "statement", "remove return;");
    private static readonly MutatorDescriptor s_removeThrow = new("statement.remove-throw", "statement", "remove throw");
    private static readonly MutatorDescriptor s_removeBreak = new("statement.remove-break", "statement", "remove break in a loop");
    private static readonly MutatorDescriptor s_removeContinue = new("statement.remove-continue", "statement", "remove continue");
    private static readonly MutatorDescriptor s_breakToContinue = new("statement.break-to-continue", "statement", "break → continue");
    private static readonly MutatorDescriptor s_continueToBreak = new("statement.continue-to-break", "statement", "continue → break");
    private static readonly MutatorDescriptor s_removeYieldReturn = new("statement.remove-yield-return", "statement", "remove yield return");
    private static readonly MutatorDescriptor s_removeYieldBreak = new("statement.remove-yield-break", "statement", "remove yield break");
    private static readonly MutatorDescriptor s_removeGoto = new("statement.remove-goto", "statement", "remove goto");

    public IReadOnlyList<MutatorDescriptor> Descriptors { get; } =
        [
            s_removeVoidCall, s_removeExpression, s_removeReturn, s_removeThrow, s_removeBreak, s_removeContinue, s_breakToContinue,
            s_continueToBreak, s_removeYieldReturn, s_removeYieldBreak, s_removeGoto,
        ];

    public IReadOnlyList<SyntaxKind> Kinds { get; } =
    [
        SyntaxKind.ExpressionStatement, SyntaxKind.ReturnStatement, SyntaxKind.ThrowStatement,
        SyntaxKind.BreakStatement, SyntaxKind.ContinueStatement, SyntaxKind.YieldReturnStatement, SyntaxKind.YieldBreakStatement,
        SyntaxKind.GotoStatement,
    ];

    public bool RequiresTypeCheck => false;

    public void Mutate(SyntaxNode node, SemanticModel model, List<MutationCandidate> output, CancellationToken cancellationToken)
    {
        switch (node)
        {
            case ExpressionStatementSyntax { Expression: InvocationExpressionSyntax invocation }:
                if (model.GetSymbolInfo(invocation, cancellationToken).Symbol is IMethodSymbol method && !IsExempt(method))
                {
                    MutatorDescriptor descriptor = method.ReturnsVoid ? s_removeVoidCall : s_removeExpression;
                    output.Add(new(node, Block(), descriptor.Id, descriptor.Description));
                }

                break;

            case ExpressionStatementSyntax { Expression: var expression }:
                if (CanRemove(expression, model, cancellationToken))
                {
                    output.Add(new(node, Block(), s_removeExpression.Id, s_removeExpression.Description));
                }

                break;

            case ReturnStatementSyntax { Expression: null } when !IsLastStatementOfBody(node) && KeepsFlowValid(node, model, cancellationToken):
                output.Add(new(node, Block(), s_removeReturn.Id, s_removeReturn.Description));
                break;

            case ThrowStatementSyntax when KeepsFlowValid(node, model, cancellationToken):
                output.Add(new(node, Block(), s_removeThrow.Id, s_removeThrow.Description));
                break;

            case BreakStatementSyntax when IsDirectlyInLoop(node):
                output.Add(new(node, ContinueStatement(), s_breakToContinue.Id, s_breakToContinue.Description));
                if (KeepsFlowValid(node, model, cancellationToken))
                {
                    output.Add(new(node, Block(), s_removeBreak.Id, s_removeBreak.Description));
                }

                break;

            case YieldStatementSyntax when node.IsKind(SyntaxKind.YieldReturnStatement):
                output.Add(new(node, Block(), s_removeYieldReturn.Id, s_removeYieldReturn.Description));
                break;

            case YieldStatementSyntax when KeepsFlowValid(node, model, cancellationToken):
                output.Add(new(node, Block(), s_removeYieldBreak.Id, s_removeYieldBreak.Description));
                break;

            case GotoStatementSyntax when node.IsKind(SyntaxKind.GotoStatement) && KeepsFlowValid(node, model, cancellationToken):
                output.Add(new(node, Block(), s_removeGoto.Id, s_removeGoto.Description));
                break;

            case ContinueStatementSyntax:
                output.Add(new(node, BreakStatement(), s_continueToBreak.Id, s_continueToBreak.Description));
                if (!IsLastStatementOfLoopBody(node) && KeepsFlowValid(node, model, cancellationToken))
                {
                    output.Add(new(node, Block(), s_removeContinue.Id, s_removeContinue.Description));
                }

                break;
        }
    }

    /// <summary>
    /// Assignments, increments, awaits, conditional calls and object creations can go. An assignment that is the
    /// only one a local or out parameter gets before it is read cannot.
    /// </summary>
    private static bool CanRemove(ExpressionSyntax expression, SemanticModel model, CancellationToken cancellationToken)
    {
        switch (expression)
        {
            case AssignmentExpressionSyntax assignment when assignment.IsKind(SyntaxKind.SimpleAssignmentExpression):
                if (assignment.Left is TupleExpressionSyntax or DeclarationExpressionSyntax
                    || (assignment.Left is IdentifierNameSyntax { Identifier.ValueText: "_" }))
                {
                    return assignment.Left is IdentifierNameSyntax; // "_ = x" discards: removing it drops the evaluation
                }

                return model.GetSymbolInfo(assignment.Left, cancellationToken).Symbol switch
                {
                    ILocalSymbol local => HasInitializer(local, cancellationToken),
                    IParameterSymbol parameter => parameter.RefKind != RefKind.Out,
                    null => false,
                    _ => true,
                };
            case AssignmentExpressionSyntax:
            case AwaitExpressionSyntax:
            case ConditionalAccessExpressionSyntax:
            case BaseObjectCreationExpressionSyntax:
                return true;
            case PostfixUnaryExpressionSyntax or PrefixUnaryExpressionSyntax:
                return expression.Kind() is SyntaxKind.PostIncrementExpression or SyntaxKind.PostDecrementExpression
                    or SyntaxKind.PreIncrementExpression or SyntaxKind.PreDecrementExpression;
            default:
                return false;
        }
    }

    private static bool HasInitializer(ILocalSymbol local, CancellationToken cancellationToken)
    {
        foreach (SyntaxReference reference in local.DeclaringSyntaxReferences)
        {
            if (reference.GetSyntax(cancellationToken) is VariableDeclaratorSyntax { Initializer: not null })
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// True when the code after the removed jump is already reachable another way, so removing it cannot leave
    /// a value-returning method without a return or make a fall-through between switch cases.
    /// </summary>
    internal static bool KeepsFlowValid(SyntaxNode jump, SemanticModel model, CancellationToken cancellationToken)
    {
        SyntaxNode node = jump;
        while (node.Parent is { } parent)
        {
            switch (parent)
            {
                case BlockSyntax block:
                    if (block.Statements.Last() != node)
                    {
                        return false; // the statements after it were unreachable
                    }

                    node = block;
                    continue;
                case IfStatementSyntax ifStatement:
                    // The end of the if was reachable already when the other branch can finish.
                    StatementSyntax? other = ifStatement.Statement == node ? ifStatement.Else?.Statement : ifStatement.Statement;
                    return other is null || model.AnalyzeControlFlow(other)?.EndPointIsReachable == true;
                case ElseClauseSyntax:
                    node = parent;
                    continue;
                case ForEachStatementSyntax or ForEachVariableStatementSyntax:
                    return true;
                case WhileStatementSyntax loop:
                    return !loop.Condition.IsKind(SyntaxKind.TrueLiteralExpression);
                case DoStatementSyntax loop:
                    return !loop.Condition.IsKind(SyntaxKind.TrueLiteralExpression);
                case ForStatementSyntax loop:
                    return loop.Condition is not null && !loop.Condition.IsKind(SyntaxKind.TrueLiteralExpression);
                case TryStatementSyntax or CatchClauseSyntax or FinallyClauseSyntax or UsingStatementSyntax or LockStatementSyntax
                    or CheckedStatementSyntax or UnsafeStatementSyntax or FixedStatementSyntax or LabeledStatementSyntax:
                    node = parent;
                    continue;
                case BaseMethodDeclarationSyntax or AccessorDeclarationSyntax or LocalFunctionStatementSyntax:
                    // An iterator may run off its end, whatever it returns.
                    return model.GetDeclaredSymbol(parent, cancellationToken) is IMethodSymbol method
                        && (IsVoidLike(method) || method.IsIterator)
                        && !method.Parameters.Any(p => p.RefKind == RefKind.Out);
                default:
                    return false; // switch sections, lambdas and anything else
            }
        }

        return false;
    }

    private static bool IsVoidLike(IMethodSymbol method) =>
        method.ReturnsVoid
        || (method.IsAsync && method.ReturnType is INamedTypeSymbol { IsGenericType: false });

    private static bool IsLastStatementOfBody(SyntaxNode node) =>
        node.Parent is BlockSyntax block && block.Statements.Last() == node
        && block.Parent is BaseMethodDeclarationSyntax or AccessorDeclarationSyntax or LocalFunctionStatementSyntax or AnonymousFunctionExpressionSyntax;

    private static bool IsLastStatementOfLoopBody(SyntaxNode node) =>
        node.Parent is WhileStatementSyntax or DoStatementSyntax or ForStatementSyntax or ForEachStatementSyntax or ForEachVariableStatementSyntax
        || (node.Parent is BlockSyntax block && block.Statements.Last() == node
            && block.Parent is WhileStatementSyntax or DoStatementSyntax or ForStatementSyntax or ForEachStatementSyntax or ForEachVariableStatementSyntax);

    private static bool IsExempt(IMethodSymbol method)
    {
        // Removing a call that never returns (throw helpers) changes control flow the compiler relies on.
        foreach (AttributeData attribute in method.GetAttributes())
        {
            if (attribute.AttributeClass?.Name == "DoesNotReturnAttribute")
            {
                return true;
            }
        }

        return method.IsPartialDefinition && method.PartialImplementationPart is null;
    }

    private static bool IsDirectlyInLoop(SyntaxNode node)
    {
        for (SyntaxNode? current = node.Parent; current is not null; current = current.Parent)
        {
            switch (current)
            {
                case SwitchStatementSyntax:
                    return false;
                case WhileStatementSyntax or DoStatementSyntax or ForStatementSyntax or ForEachStatementSyntax or ForEachVariableStatementSyntax:
                    return true;
                case MemberDeclarationSyntax or AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax:
                    return false;
            }
        }

        return false;
    }
}
