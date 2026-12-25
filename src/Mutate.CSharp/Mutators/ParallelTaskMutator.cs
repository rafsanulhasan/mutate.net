using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using MutateNet.Core;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace MutateNet.CSharp.Mutators;

/// <summary>
/// Several tasks at once: <c>Task.WhenAll</c> ↔ <c>Task.WhenAny</c>, and the loops <c>Parallel.ForEach</c> and
/// <c>Parallel.ForEachAsync</c>. The replacements call <c>MutantParallel</c> in the runtime: <c>WhenAll</c> and
/// <c>WhenAny</c> have different types, so a plain swap compiles only where the result is unused, and what it does would
/// depend on which tasks happen to be done.
/// </summary>
internal sealed class ParallelTaskMutator : IMutator
{
    private const string Runtime = "global::MutateNet.Runtime.MutantParallel.";

    private static readonly MutatorDescriptor s_whenAll = new(
        LeftoverTasks.WhenAllToWhenAny, "async", "Task.WhenAll() → Task.WhenAny()");

    private static readonly MutatorDescriptor s_whenAny = new(
        "async.whenany-to-whenall", "async", "Task.WhenAny() → Task.WhenAll()");

    private static readonly MutatorDescriptor s_firstItem = new(
        "parallel.first-item-only", "parallel", "Parallel.ForEach and Parallel.ForEachAsync handle only the first item");

    private static readonly MutatorDescriptor s_ignoreFailures = new(
        "parallel.ignore-failures", "parallel", "the exceptions of Parallel.ForEachAsync are lost");

    private static readonly MutatorDescriptor s_oneAtATime = new(
        "parallel.one-at-a-time", "parallel", "Parallel.ForEach and Parallel.ForEachAsync run one item at a time") { Profile = MutatorProfile.Strong };

    public IReadOnlyList<MutatorDescriptor> Descriptors { get; } = [s_whenAll, s_whenAny, s_firstItem, s_ignoreFailures, s_oneAtATime];

    public IReadOnlyList<SyntaxKind> Kinds { get; } = [SyntaxKind.InvocationExpression];

    // The replacements call the runtime, which the original compilation does not hold yet, so they cannot be bound there.
    // Their types match by construction: each helper has the overloads and the return types of what it replaces.
    public void Mutate(SyntaxNode node, SemanticModel model, List<MutationCandidate> output, CancellationToken cancellationToken)
    {
        var invocation = (InvocationExpressionSyntax)node;
        SimpleNameSyntax? name = invocation.Expression switch
        {
            MemberAccessExpressionSyntax access => access.Name,
            SimpleNameSyntax simple => simple, // using static
            _ => null,
        };

        if (name?.Identifier.ValueText is not ("WhenAll" or "WhenAny" or "ForEach" or "ForEachAsync")
            || invocation.ArgumentList.Arguments is not { Count: > 0 } arguments
            || arguments.Any(a => a.NameColon is not null)
            || model.GetSymbolInfo(invocation, cancellationToken).Symbol is not IMethodSymbol { IsStatic: true } method
            || method.ContainingType.ContainingNamespace?.ToDisplayString() != "System.Threading.Tasks")
        {
            return;
        }

        switch (method.ContainingType.MetadataName, method.Name)
        {
            case ("Task", "WhenAll" or "WhenAny") when !PassesSpan(arguments, model, cancellationToken):
                When(invocation, name, method.Name == "WhenAll", output);
                break;
            case ("Parallel", "ForEach" or "ForEachAsync"):
                Loop(invocation, method, output);
                break;
        }
    }

    private static void When(InvocationExpressionSyntax invocation, SimpleNameSyntax name, bool all, List<MutationCandidate> output)
    {
        SimpleNameSyntax helper = name.WithIdentifier(Identifier(all ? "WhenFirst" : "WhenLast")).WithoutTrivia();
        InvocationExpressionSyntax replacement = invocation.WithExpression(ParseExpression(Runtime + helper)).WithoutTrivia();
        MutatorDescriptor descriptor = all ? s_whenAll : s_whenAny;
        SimpleNameSyntax other = name.WithIdentifier(Identifier(all ? "WhenAny" : "WhenAll")).WithoutTrivia();
        output.Add(new(invocation, replacement, descriptor.Id, descriptor.Description) { Shown = Show(invocation.ReplaceNode(name, other)) });
    }

    private static void Loop(InvocationExpressionSyntax invocation, IMethodSymbol method, List<MutationCandidate> output)
    {
        SeparatedSyntaxList<ArgumentSyntax> arguments = invocation.ArgumentList.Arguments;
        ExpressionSyntax source = arguments[0].Expression;

        // A Partitioner has no first item to take.
        string? first = method.Parameters[0].Type.MetadataName switch
        {
            "IEnumerable`1" => "FirstItem",
            "IAsyncEnumerable`1" => "FirstItemAsync",
            _ => null,
        };
        if (first is not null)
        {
            Add(s_firstItem, With(arguments.Replace(arguments[0], Argument(Call(first, source)))), $"{Show(source)}.Take(1)", 0);
        }

        // The body never comes second when there are options or a token.
        switch (method.Parameters[1].Type.Name)
        {
            case "ParallelOptions":
                Add(s_oneAtATime, With(arguments.Replace(arguments[1], Argument(Call("OneAtATime", arguments[1].Expression)))), "new ParallelOptions { MaxDegreeOfParallelism = 1 }", 1);
                break;
            case "CancellationToken":
                Add(s_oneAtATime, With(arguments.Replace(arguments[1], Argument(Call("OneAtATimeUntil", arguments[1].Expression)))), "new ParallelOptions { MaxDegreeOfParallelism = 1 }", 1);
                break;
            default:
                SeparatedSyntaxList<ArgumentSyntax> added = arguments.Insert(1, Argument(Call("OneAtATimeUntil", ParseExpression("default(global::System.Threading.CancellationToken)"))));
                Add(s_oneAtATime, With(added), "new ParallelOptions { MaxDegreeOfParallelism = 1 }", 1);
                break;
        }

        if (method.Name == "ForEachAsync")
        {
            InvocationExpressionSyntax replacement = Call("IgnoreFailures", invocation);
            output.Add(new(invocation, replacement, s_ignoreFailures.Id, s_ignoreFailures.Description)
            {
                Shown = $"{Show(invocation)} /* exceptions ignored */",
            });
        }

        InvocationExpressionSyntax With(SeparatedSyntaxList<ArgumentSyntax> changed) =>
            invocation.WithArgumentList(invocation.ArgumentList.WithArguments(changed)).WithoutTrivia();

        void Add(MutatorDescriptor descriptor, InvocationExpressionSyntax replacement, string shown, int changed)
        {
            ArgumentSyntax argument = replacement.ArgumentList.Arguments[changed];
            output.Add(new(invocation, replacement, descriptor.Id, descriptor.Description)
            {
                Shown = Show(replacement.ReplaceNode(argument, Argument(ParseExpression(shown)))),
            });
        }
    }

    private static InvocationExpressionSyntax Call(string helper, ExpressionSyntax argument) =>
        InvocationExpression(ParseExpression(Runtime + helper), ArgumentList(SingletonSeparatedList(Argument(argument.WithoutTrivia()))));

    private static string Show(SyntaxNode node) => node.NormalizeWhitespace().ToString();

    /// <summary>True for <c>Task.WhenAll(span)</c>: the helpers take arrays and sequences.</summary>
    private static bool PassesSpan(SeparatedSyntaxList<ArgumentSyntax> arguments, SemanticModel model, CancellationToken cancellationToken) =>
        arguments is [var only] && model.GetTypeInfo(only.Expression, cancellationToken).Type?.Name is "Span" or "ReadOnlySpan";
}
