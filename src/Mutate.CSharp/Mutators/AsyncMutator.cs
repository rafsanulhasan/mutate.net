using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using MutateNet.Core;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace MutateNet.CSharp.Mutators;

/// <summary>
/// <c>x.ConfigureAwait(false)</c> on a <c>Task</c> or <c>ValueTask</c> → resume on the caller's context, made
/// testable: while the mutant is active the await fails once its task completes, as it would deadlock a caller
/// blocking on a single-threaded context (see <c>MutantAwait.ResumeOnCapturedContext</c>). Flipping the flag
/// instead, as Stryker.NET does, gives a mutant whose fate depends on whether the test host has a
/// SynchronizationContext and on timing.
/// </summary>
internal sealed class AsyncMutator : IMutator
{
    private static readonly MutatorDescriptor s_capture = new(
        "async.configure-await-capture", "async", "ConfigureAwait(false) → resume on the caller's context (the await fails, as a blocking caller would deadlock)");

    private static readonly string[] s_taskTypes =
        ["System.Threading.Tasks.Task", "System.Threading.Tasks.Task`1", "System.Threading.Tasks.ValueTask", "System.Threading.Tasks.ValueTask`1"];

    public IReadOnlyList<MutatorDescriptor> Descriptors { get; } = [s_capture];

    public IReadOnlyList<SyntaxKind> Kinds { get; } = [SyntaxKind.InvocationExpression];

    // The replacement calls the runtime, which the original compilation does not hold yet, so it cannot be bound
    // there. Its type matches by construction: each overload returns what ConfigureAwait returns for its task type.
    public bool RequiresTypeCheck => false;

    public void Mutate(SyntaxNode node, SemanticModel model, List<MutationCandidate> output, CancellationToken cancellationToken)
    {
        var invocation = (InvocationExpressionSyntax)node;
        if (!IsConfigureAwaitFalse(invocation)
            || invocation.Expression is not MemberAccessExpressionSyntax access
            || model.GetSymbolInfo(invocation, cancellationToken).Symbol is not IMethodSymbol method
            || !s_taskTypes.Contains($"{method.ContainingType.ContainingNamespace?.ToDisplayString()}.{method.ContainingType.MetadataName}"))
        {
            return;
        }

        // The ValueTask overloads exist only where the runtime can see ValueTask.
        if (method.ContainingType.Name == "ValueTask" && !HasValueTaskOverloads(invocation.SyntaxTree))
        {
            return;
        }

        ExpressionSyntax replacement = InvocationExpression(
            ParseExpression("global::MutateNet.Runtime.MutantAwait.ResumeOnCapturedContext"),
            ArgumentList(SingletonSeparatedList(Argument(access.Expression.WithoutTrivia()))));
        output.Add(new(invocation, replacement, s_capture.Id, s_capture.Description));
    }

    /// <summary>True for <c>x.ConfigureAwait(false)</c>, by syntax alone (the boolean mutator uses it too).</summary>
    internal static bool IsConfigureAwaitFalse(InvocationExpressionSyntax invocation) =>
        invocation.Expression is MemberAccessExpressionSyntax { Name.Identifier.ValueText: "ConfigureAwait" }
        && invocation.ArgumentList.Arguments is [{ NameColon: null, Expression: var argument }]
        && argument.IsKind(SyntaxKind.FalseLiteralExpression);

    private static bool HasValueTaskOverloads(SyntaxTree tree) =>
        tree.Options.PreprocessorSymbolNames.Any(s => s is "NETCOREAPP" or "NETSTANDARD2_1_OR_GREATER");
}
