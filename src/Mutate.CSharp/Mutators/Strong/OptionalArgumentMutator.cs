using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using MutateNet.Core;
using MutateNet.CSharp.Mutators.Reactive;

namespace MutateNet.CSharp.Mutators.Strong;

/// <summary>
/// Drops an argument that binds to an optional parameter, so the parameter takes its default (strong profile): the
/// last positional argument, or any named one. The call must still bind to the same method, and an argument equal to
/// the default (an equivalent mutant) is left alone. Format providers are left to <see cref="CultureMutator"/>, and
/// caller-info parameters to the compiler.
/// </summary>
internal sealed class OptionalArgumentMutator : IMutator
{
    private static readonly MutatorDescriptor s_remove = new("argument.remove-optional", "argument", "drop an argument to an optional parameter: M(a, b) → M(a)") { Profile = MutatorProfile.Strong };

    public IReadOnlyList<MutatorDescriptor> Descriptors { get; } = [s_remove];

    public IReadOnlyList<SyntaxKind> Kinds { get; } = [SyntaxKind.InvocationExpression, SyntaxKind.ObjectCreationExpression];

    public bool RequiresTypeCheck => true;

    public void Mutate(SyntaxNode node, SemanticModel model, List<MutationCandidate> output, CancellationToken cancellationToken)
    {
        ArgumentListSyntax? list = node switch
        {
            InvocationExpressionSyntax invocation => invocation.ArgumentList,
            ObjectCreationExpressionSyntax creation => creation.ArgumentList,
            _ => null,
        };

        if (list is not { Arguments.Count: > 0 } || model.GetSymbolInfo(node, cancellationToken).Symbol is not IMethodSymbol method)
        {
            return;
        }

        INamedTypeSymbol? formatProvider = model.Compilation.GetTypeByMetadataName("System.IFormatProvider");
        SeparatedSyntaxList<ArgumentSyntax> arguments = list.Arguments;
        int lastPositional = arguments.TakeWhile(a => a.NameColon is null).Count() - 1;
        for (int i = 0; i < arguments.Count; i++)
        {
            ArgumentSyntax argument = arguments[i];
            if ((argument.NameColon is null && i != lastPositional)
                || !argument.RefKindKeyword.IsKind(SyntaxKind.None)
                || ArgumentMapping.Parameter(method, arguments, i) is not { IsOptional: true, IsParams: false } parameter
                || IsCallerInfo(parameter)
                || ReactiveUIMutator.IsCanExecute(method, parameter)
                || CultureMutator.IsFormatProvider(parameter.Type, formatProvider)
                || IsDefault(argument.Expression, parameter, model, cancellationToken))
            {
                continue;
            }

            SyntaxNode replacement = (node switch
            {
                InvocationExpressionSyntax invocation => invocation.WithArgumentList(list.WithArguments(arguments.RemoveAt(i))),
                _ => (SyntaxNode)((ObjectCreationExpressionSyntax)node).WithArgumentList(list.WithArguments(arguments.RemoveAt(i))),
            }).WithoutTrivia();

            // The same method must still be called, now with the parameter's default.
            if (model.GetSpeculativeSymbolInfo(node.SpanStart, (ExpressionSyntax)replacement, SpeculativeBindingOption.BindAsExpression).Symbol is IMethodSymbol bound
                && SymbolEqualityComparer.Default.Equals(bound.OriginalDefinition, method.OriginalDefinition))
            {
                output.Add(new(node, replacement, s_remove.Id, s_remove.Description));
            }
        }
    }

    private static bool IsCallerInfo(IParameterSymbol parameter) =>
        parameter.GetAttributes().Any(a => a.AttributeClass?.Name is "CallerMemberNameAttribute" or "CallerFilePathAttribute"
            or "CallerLineNumberAttribute" or "CallerArgumentExpressionAttribute");

    /// <summary>True when the argument is the parameter's default already: dropping it changes nothing.</summary>
    private static bool IsDefault(ExpressionSyntax expression, IParameterSymbol parameter, SemanticModel model, CancellationToken cancellationToken)
    {
        if (expression.IsKind(SyntaxKind.DefaultLiteralExpression) || expression.IsKind(SyntaxKind.DefaultExpression))
        {
            return true;
        }

        Optional<object?> constant = model.GetConstantValue(expression, cancellationToken);
        if (!constant.HasValue || !parameter.HasExplicitDefaultValue)
        {
            return false;
        }

        object? value = constant.Value, defaultValue = parameter.ExplicitDefaultValue;
        try
        {
            // 0 for a long parameter whose default is 0L: compare numbers as numbers.
            return value is not (null or string or char) && defaultValue is not (null or string or char)
                ? Convert.ToDecimal(value, System.Globalization.CultureInfo.InvariantCulture) == Convert.ToDecimal(defaultValue, System.Globalization.CultureInfo.InvariantCulture)
                : Equals(value, defaultValue);
        }
        catch (OverflowException)
        {
            return Equals(value, defaultValue);
        }
    }
}
