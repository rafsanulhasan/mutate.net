using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using MutateNet.Core;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace MutateNet.CSharp.Mutators;

/// <summary>Removes calls to void methods and swaps <c>break</c> and <c>continue</c> inside loops.</summary>
internal sealed class StatementMutator : IMutator
{
    private static readonly MutatorDescriptor s_removeVoidCall = new("statement.remove-void-call", "statement", "remove a call to a void method");
    private static readonly MutatorDescriptor s_breakToContinue = new("statement.break-to-continue", "statement", "break → continue");
    private static readonly MutatorDescriptor s_continueToBreak = new("statement.continue-to-break", "statement", "continue → break");

    public IReadOnlyList<MutatorDescriptor> Descriptors { get; } = [s_removeVoidCall, s_breakToContinue, s_continueToBreak];

    public IReadOnlyList<SyntaxKind> Kinds { get; } =
        [SyntaxKind.ExpressionStatement, SyntaxKind.BreakStatement, SyntaxKind.ContinueStatement];

    public bool RequiresTypeCheck => false;

    public void Mutate(SyntaxNode node, SemanticModel model, List<MutationCandidate> output, CancellationToken cancellationToken)
    {
        switch (node)
        {
            case ExpressionStatementSyntax { Expression: InvocationExpressionSyntax invocation }:
                if (model.GetSymbolInfo(invocation, cancellationToken).Symbol is IMethodSymbol { ReturnsVoid: true } method
                    && !IsExempt(method))
                {
                    output.Add(new(node, Block(), s_removeVoidCall.Id, s_removeVoidCall.Description));
                }

                break;

            case BreakStatementSyntax when IsDirectlyInLoop(node):
                output.Add(new(node, ContinueStatement(), s_breakToContinue.Id, s_breakToContinue.Description));
                break;

            case ContinueStatementSyntax:
                output.Add(new(node, BreakStatement(), s_continueToBreak.Id, s_continueToBreak.Description));
                break;
        }
    }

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
