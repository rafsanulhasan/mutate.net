using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using MutateNet.Core;
using MutateNet.CSharp.Mutators.Strong;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace MutateNet.CSharp.Mutators.Reactive;

/// <summary>
/// Mutates ReactiveUI view models: a property that changes without telling anyone, an observed property that sends only
/// its first value or all but the first, and a command that can run when it should not. Works with ReactiveUI on
/// System.Reactive (up to 23) and on its own ReactiveUI.Primitives (24 and later).
/// </summary>
internal sealed class ReactiveUIMutator : IMutator
{
    private static readonly MutatorDescriptor s_notify = Descriptor("skip-notification", "this.RaiseAndSetIfChanged(ref f, v) → f = v: PropertyChanged is not raised");
    private static readonly MutatorDescriptor s_noInitial = Descriptor("no-initial-value", "WhenAnyValue(...) → WhenAnyValue(...).Skip(1): the current value is not sent");
    private static readonly MutatorDescriptor s_onlyInitial = Descriptor("only-initial-value", "WhenAnyValue(...) → WhenAnyValue(...).Take(1): later changes are not sent");
    private static readonly MutatorDescriptor s_dropCanExecute = Descriptor("drop-can-execute", "ReactiveCommand.Create(run, canExecute) → ReactiveCommand.Create(run)");
    private static readonly MutatorDescriptor s_negateCanExecute = Descriptor("negate-can-execute", "ReactiveCommand.Create(run, canExecute) → ReactiveCommand.Create(run, !canExecute)");
    private static readonly MutatorDescriptor s_suppress = Descriptor("remove-suppress", "SuppressChangeNotifications() and DelayChangeNotifications() → nothing is held back");

    public IReadOnlyList<MutatorDescriptor> Descriptors { get; } = [s_notify, s_noInitial, s_onlyInitial, s_dropCanExecute, s_negateCanExecute, s_suppress];

    public IReadOnlyList<SyntaxKind> Kinds { get; } = [SyntaxKind.InvocationExpression];

    public bool RequiresTypeCheck => true;

    /// <summary>True for the <c>canExecute</c> of a command, which <see cref="s_dropCanExecute"/> takes away.</summary>
    public static bool IsCanExecute(IMethodSymbol method, IParameterSymbol parameter) =>
        parameter.Name == "canExecute" && method.ContainingType.Name == "ReactiveCommand" && ReactiveTypes.IsIn(method, "ReactiveUI");

    public void Mutate(SyntaxNode node, SemanticModel model, List<MutationCandidate> output, CancellationToken cancellationToken)
    {
        var invocation = (InvocationExpressionSyntax)node;
        string? name = invocation.Expression switch
        {
            MemberAccessExpressionSyntax access => access.Name.Identifier.ValueText,
            SimpleNameSyntax simple => simple.Identifier.ValueText,
            _ => null,
        };
        bool isCommand = name?.StartsWith("Create", StringComparison.Ordinal) == true;
        if ((!isCommand && name is not ("RaiseAndSetIfChanged" or "WhenAnyValue" or "WhenAny" or "SuppressChangeNotifications" or "DelayChangeNotifications"))
            || ReactiveTypes.Of(model) is not { ReactiveUI: true } libraries
            || model.GetSymbolInfo(invocation, cancellationToken).Symbol is not IMethodSymbol method
            || !ReactiveTypes.IsIn(method, "ReactiveUI"))
        {
            return;
        }

        SeparatedSyntaxList<ArgumentSyntax> arguments = invocation.ArgumentList.Arguments;
        switch (name)
        {
            case "RaiseAndSetIfChanged":
                if (arguments.FirstOrDefault(a => a.RefKindKeyword.IsKind(SyntaxKind.RefKeyword)) is { } field
                    && arguments.IndexOf(field) is var at && at + 1 < arguments.Count)
                {
                    ExpressionSyntax assignment = AssignmentExpression(SyntaxKind.SimpleAssignmentExpression, field.Expression, arguments[at + 1].Expression.WithoutTrivia());
                    Add(invocation.Parent is ExpressionStatementSyntax ? assignment : ParenthesizedExpression(assignment), s_notify);
                }

                break;

            case "WhenAnyValue" or "WhenAny":
                Add(ReactiveTypes.Call(libraries, "Skip", invocation, "1"), s_noInitial);
                Add(ReactiveTypes.Call(libraries, "Take", invocation, "1"), s_onlyInitial);
                break;

            case "SuppressChangeNotifications" or "DelayChangeNotifications":
                Add(ParseExpression(libraries.Rx ? "global::System.Reactive.Disposables.Disposable.Empty" : "global::ReactiveUI.Primitives.Disposables.Scope.Empty"), s_suppress);
                break;

            default:
                for (int i = 0; i < arguments.Count; i++)
                {
                    ArgumentSyntax argument = arguments[i];
                    if (ArgumentMapping.Parameter(method, arguments, i) is not { } parameter || !IsCanExecute(method, parameter)
                        || argument.Expression.IsKind(SyntaxKind.NullLiteralExpression))
                    {
                        continue;
                    }

                    // An argument with others behind it keeps its place.
                    Add(WithArguments(argument.NameColon is not null || i == arguments.Count - 1
                        ? arguments.RemoveAt(i)
                        : arguments.Replace(argument, argument.WithExpression(LiteralExpression(SyntaxKind.NullLiteralExpression)))), s_dropCanExecute);
                    Add(WithArguments(arguments.Replace(argument, argument.WithExpression(
                        ReactiveTypes.Call(libraries, "Select", argument.Expression, "static can => !can")))), s_negateCanExecute);
                    break;
                }

                break;
        }

        InvocationExpressionSyntax WithArguments(SeparatedSyntaxList<ArgumentSyntax> list) => invocation.WithArgumentList(invocation.ArgumentList.WithArguments(list));

        void Add(ExpressionSyntax replacement, MutatorDescriptor descriptor) =>
            output.Add(new(invocation, replacement.WithoutTrivia(), descriptor.Id, descriptor.Description));
    }

    private static MutatorDescriptor Descriptor(string id, string description) => new($"reactiveui.{id}", "reactiveui", description);
}

/// <summary>
/// Turns a two-way binding of a view into a one-way one: what the user types does not reach the view model. The two
/// methods return different types, so this only happens where the binding is a statement or is handed to one
/// (<c>this.Bind(...).DisposeWith(d);</c>, <c>d(this.Bind(...));</c>).
/// </summary>
internal sealed class ReactiveUIBindingMutator : IMutator
{
    private static readonly MutatorDescriptor s_oneWay = new("reactiveui.bind-to-one-way", "reactiveui", "this.Bind(...) → this.OneWayBind(...): the view model does not get what the user types");

    public IReadOnlyList<MutatorDescriptor> Descriptors { get; } = [s_oneWay];

    public IReadOnlyList<SyntaxKind> Kinds { get; } = [SyntaxKind.InvocationExpression];

    public void Mutate(SyntaxNode node, SemanticModel model, List<MutationCandidate> output, CancellationToken cancellationToken)
    {
        var invocation = (InvocationExpressionSyntax)node;
        if (invocation.Expression is not MemberAccessExpressionSyntax { Name: IdentifierNameSyntax { Identifier.ValueText: "Bind" } } access
            || invocation.ArgumentList.Arguments.Count is not (3 or 5)
            || !ReactiveTypes.Of(model).ReactiveUI)
        {
            return;
        }

        InvocationExpressionSyntax whole = invocation;
        while (whole.Parent switch
        {
            MemberAccessExpressionSyntax { Parent: InvocationExpressionSyntax chained } => chained,
            ArgumentSyntax { Parent.Parent: InvocationExpressionSyntax outer } => outer,
            _ => null,
        } is { } around)
        {
            whole = around;
        }

        if (whole.Parent is not ExpressionStatementSyntax
            || model.GetSymbolInfo(invocation, cancellationToken).Symbol is not IMethodSymbol method
            || !ReactiveTypes.IsIn(method, "ReactiveUI"))
        {
            return;
        }

        // With converters, the one from the view to the view model goes.
        SeparatedSyntaxList<ArgumentSyntax> arguments = invocation.ArgumentList.Arguments;
        InvocationExpressionSyntax oneWay = invocation
            .WithExpression(access.WithName(IdentifierName("OneWayBind")))
            .WithArgumentList(invocation.ArgumentList.WithArguments(arguments.Count == 5 ? arguments.RemoveAt(4) : arguments));
        InvocationExpressionSyntax replacement = whole.ReplaceNode(invocation, oneWay).WithoutTrivia();
        if (model.GetSpeculativeSymbolInfo(whole.SpanStart, replacement, SpeculativeBindingOption.BindAsExpression).Symbol is not null)
        {
            output.Add(new(whole, replacement, s_oneWay.Id, s_oneWay.Description));
        }
    }
}
