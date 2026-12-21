using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using MutateNet.Core;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace MutateNet.CSharp.Mutators;

/// <summary>
/// <c>ConfigureAwait</c> on a <c>Task</c> or <c>ValueTask</c>, made testable. Flipping the flag, as Stryker.NET
/// does, gives a mutant whose fate depends on whether the test host has a SynchronizationContext and on whether the
/// task is still running at the await, so each direction gets a runtime helper that settles both:
/// <list type="bullet">
/// <item><c>x.ConfigureAwait(false)</c> → resume on the caller's context: the await fails once its task completes,
/// as it would deadlock a caller blocking on a single-threaded context (<c>MutantAwait.ResumeOnCapturedContext</c>).
/// Off by default: it is killed by being reached.</item>
/// <item><c>x.ConfigureAwait(true)</c> → resume off the caller's context: with a context captured, the code after
/// the await always runs on the thread pool, never inline on the context; without one, it awaits as the original
/// does (<c>MutantAwait.ResumeOffCapturedContext</c>).</item>
/// </list>
/// </summary>
internal sealed class AsyncMutator : IMutator
{
    private static readonly MutatorDescriptor s_capture = new(
        "async.configure-await-capture", "async", "ConfigureAwait(false) → resume on the caller's context (the await fails, as a blocking caller would deadlock)")
    {
        // Any test that reaches the await kills it, also when the same change made by hand passes every test, so by
        // default it would count as caught what no test checks.
        OptIn = true,
    };

    private static readonly MutatorDescriptor s_release = new(
        "async.configure-await-release", "async", "ConfigureAwait(true) → resume off the caller's context (always on the thread pool when a context is captured)");

    private static readonly string[] s_taskTypes =
        ["System.Threading.Tasks.Task", "System.Threading.Tasks.Task`1", "System.Threading.Tasks.ValueTask", "System.Threading.Tasks.ValueTask`1"];

    public IReadOnlyList<MutatorDescriptor> Descriptors { get; } = [s_capture, s_release];

    public IReadOnlyList<SyntaxKind> Kinds { get; } = [SyntaxKind.InvocationExpression];

    // The replacement calls the runtime, which the original compilation does not hold yet, so it cannot be bound
    // there. Its type matches by construction: each overload returns what ConfigureAwait returns for its task type.
    public bool RequiresTypeCheck => false;

    public void Mutate(SyntaxNode node, SemanticModel model, List<MutationCandidate> output, CancellationToken cancellationToken)
    {
        var invocation = (InvocationExpressionSyntax)node;
        bool? continueOnCapturedContext = ConfigureAwaitFlag(invocation);
        if (continueOnCapturedContext is null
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

        // ConfigureAwait(false) → capture, ConfigureAwait(true) → release.
        (MutatorDescriptor descriptor, string helper) = continueOnCapturedContext.Value
            ? (s_release, "ResumeOffCapturedContext")
            : (s_capture, "ResumeOnCapturedContext");
        ExpressionSyntax replacement = InvocationExpression(
            ParseExpression("global::MutateNet.Runtime.MutantAwait." + helper),
            ArgumentList(SingletonSeparatedList(Argument(access.Expression.WithoutTrivia()))));
        output.Add(new(invocation, replacement, descriptor.Id, descriptor.Description));
    }

    /// <summary>
    /// The literal flag of <c>x.ConfigureAwait(true)</c> or <c>x.ConfigureAwait(false)</c>, by syntax alone (the
    /// boolean mutator uses it too), or null for any other call.
    /// </summary>
    internal static bool? ConfigureAwaitFlag(InvocationExpressionSyntax invocation) =>
        invocation.Expression is MemberAccessExpressionSyntax { Name.Identifier.ValueText: "ConfigureAwait" }
        && invocation.ArgumentList.Arguments is [{ NameColon: null, Expression: var argument }]
            ? argument.Kind() switch
            {
                SyntaxKind.TrueLiteralExpression => true,
                SyntaxKind.FalseLiteralExpression => false,
                _ => null,
            }
            : null;

    private static bool HasValueTaskOverloads(SyntaxTree tree) =>
        tree.Options.PreprocessorSymbolNames.Any(s => s is "NETCOREAPP" or "NETSTANDARD2_1_OR_GREATER");
}
