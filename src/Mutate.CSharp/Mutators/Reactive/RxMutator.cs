using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using MutateNet.Core;
using MutateNet.CSharp.Mutators.Strong;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace MutateNet.CSharp.Mutators.Reactive;

/// <summary>
/// Mutates streams of System.Reactive (Rx.NET), R3 and ReactiveUI.Primitives: operators that combine, select or time
/// values differently, operators that are left out, and errors and subscriptions nobody looks after. The ids name what an
/// operator does and not the method, so they are the same in every language and library.
/// </summary>
internal sealed class RxMutator : IMutator
{
    private static readonly ILookup<string, (string To, MutatorDescriptor Descriptor)> s_swapsByName =
        ReactiveOperators.Swaps.SelectMany(s => s.Names, (s, n) => (n.From, n.To, s.Descriptor)).ToLookup(s => s.From, s => (s.To, s.Descriptor), StringComparer.Ordinal);

    private static readonly Dictionary<string, MutatorDescriptor> s_removalsByName =
        ReactiveOperators.Removals.SelectMany(r => r.Names, (r, name) => (name, r.Descriptor)).ToDictionary(r => r.name, r => r.Descriptor, StringComparer.Ordinal);

    public IReadOnlyList<MutatorDescriptor> Descriptors { get; } = ReactiveOperators.Descriptors;

    public IReadOnlyList<SyntaxKind> Kinds { get; } = [SyntaxKind.InvocationExpression];

    public bool RequiresTypeCheck => true;

    public void Mutate(SyntaxNode node, SemanticModel model, List<MutationCandidate> output, CancellationToken cancellationToken)
    {
        var invocation = (InvocationExpressionSyntax)node;
        if (invocation.Expression is not MemberAccessExpressionSyntax access)
        {
            return;
        }

        string name = access.Name.Identifier.ValueText;
        bool isSwap = s_swapsByName.Contains(name);
        bool isRemoval = s_removalsByName.TryGetValue(name, out MutatorDescriptor? removal);
        if ((!isSwap && !isRemoval && name is not ("SelectMany" or "RefCount" or "Subscribe" or "OnError" or "OnErrorResume" or "DisposeWith" or "AddTo"))
            || !ReactiveTypes.Of(model).Any
            || model.GetSymbolInfo(invocation, cancellationToken).Symbol is not IMethodSymbol method)
        {
            return;
        }

        SeparatedSyntaxList<ArgumentSyntax> arguments = invocation.ArgumentList.Arguments;
        switch (name)
        {
            case "Subscribe":
                if (IsReactive(method))
                {
                    MutateSubscribe(invocation, method, output);
                }

                return;

            case "OnError" or "OnErrorResume":
                if (arguments.Count == 1 && (IsReactive(method) || IsObserver(method.ContainingType)))
                {
                    Add(invocation.WithExpression(access.WithName(IdentifierName("OnCompleted"))).WithArgumentList(ArgumentList()), ReactiveOperators.ErrorToCompleted);
                }

                return;

            case "DisposeWith" or "AddTo":
                // A bare name is no statement: only a call can stand on its own.
                if (IsReactive(method) && (access.Expression is InvocationExpressionSyntax || invocation.Parent is not ExpressionStatementSyntax))
                {
                    Add(access.Expression, ReactiveOperators.LeakSubscription);
                }

                return;
        }

        if (!ReactiveTypes.IsOperator(method))
        {
            return;
        }

        bool isExtension = model.GetSymbolInfo(access.Expression, cancellationToken).Symbol is not INamedTypeSymbol;
        if (name == "RefCount")
        {
            if (access.Expression is InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Publish" or "Replay" } shared })
            {
                Add(Source(shared.Expression), ReactiveOperators.RemoveShare);
            }

            return;
        }

        if (name == "SelectMany")
        {
            if (isExtension && arguments.Count == 1)
            {
                InvocationExpressionSyntax select = InvocationExpression(access.WithName(IdentifierName("Select")), invocation.ArgumentList);
                Add(InvocationExpression(MemberAccessExpression(SyntaxKind.SimpleMemberAccessExpression, select.WithoutTrailingTrivia(), IdentifierName("Switch"))), ReactiveOperators.Flatten);
            }

            return;
        }

        foreach ((string to, MutatorDescriptor descriptor) in s_swapsByName[name])
        {
            SyntaxToken identifier = Identifier(to).WithTriviaFrom(access.Name.Identifier);
            SimpleNameSyntax newName = access.Name is GenericNameSyntax generic ? generic.WithIdentifier(identifier) : IdentifierName(identifier);
            InvocationExpressionSyntax replacement = invocation.WithExpression(access.WithName(newName));
            Add(name == "Replay" ? replacement.WithArgumentList(ArgumentList()) : replacement, descriptor);
        }

        // Observable.Catch(a, b) starts a stream; a.Catch(b) goes on with one, and that one is what stays.
        if (isRemoval && isExtension)
        {
            Add(Source(access.Expression), removal!);
        }

        void Add(ExpressionSyntax replacement, MutatorDescriptor descriptor) =>
            output.Add(new(invocation, replacement.WithoutTrivia(), descriptor.Id, descriptor.Description));

        // AsObservable keeps the type of a stream that is a subject or a group.
        static InvocationExpressionSyntax Source(ExpressionSyntax stream) =>
            InvocationExpression(MemberAccessExpression(SyntaxKind.SimpleMemberAccessExpression, stream, IdentifierName("AsObservable")));
    }

    private static void MutateSubscribe(InvocationExpressionSyntax invocation, IMethodSymbol method, List<MutationCandidate> output)
    {
        SeparatedSyntaxList<ArgumentSyntax> arguments = invocation.ArgumentList.Arguments;
        for (int i = 0; i < arguments.Count; i++)
        {
            MutatorDescriptor? descriptor = ArgumentMapping.Parameter(method, arguments, i)?.Name switch
            {
                "onError" or "onErrorResume" => ReactiveOperators.DropErrorHandler,
                "onCompleted" => ReactiveOperators.DropCompletedHandler,
                _ => null,
            };
            if (descriptor is not null)
            {
                ExpressionSyntax replacement = invocation.WithArgumentList(invocation.ArgumentList.WithArguments(arguments.RemoveAt(i))).WithoutTrivia();
                output.Add(new(invocation, replacement, descriptor.Id, descriptor.Description));
            }
        }
    }

    /// <summary>The Subscribe of System.Reactive is in the namespace System, in the class ObservableExtensions.</summary>
    private static bool IsReactive(IMethodSymbol method) =>
        ReactiveTypes.IsIn(method, "System.Reactive") || ReactiveTypes.IsIn(method, "R3") || ReactiveTypes.IsIn(method, "ReactiveUI")
        || method.ContainingType.ToDisplayString() == "System.ObservableExtensions";

    private static bool IsObserver(INamedTypeSymbol type) =>
        IsObserverInterface(type) || type.AllInterfaces.Any(IsObserverInterface);

    private static bool IsObserverInterface(INamedTypeSymbol type) =>
        type is { Name: "IObserver", Arity: 1, ContainingNamespace: { Name: "System", ContainingNamespace.IsGlobalNamespace: true } };
}
