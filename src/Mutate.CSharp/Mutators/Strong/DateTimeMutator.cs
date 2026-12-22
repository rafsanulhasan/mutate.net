using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using MutateNet.Core;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace MutateNet.CSharp.Mutators.Strong;

/// <summary>
/// Flips the direction of date and time arithmetic (strong profile): <c>d.AddDays(n)</c> → <c>d.AddDays(-n)</c> on
/// <c>DateTime</c>, <c>DateTimeOffset</c>, <c>DateOnly</c> and <c>TimeOnly</c>, and <c>Add</c> ↔ <c>Subtract</c> on those and
/// <c>TimeSpan</c>.
/// </summary>
internal sealed class DateTimeMutator : IMutator
{
    private static readonly MutatorDescriptor s_negate = new("time.add-negate", "time", "d.AddDays(n) → d.AddDays(-n)") { Profile = MutatorProfile.Strong };
    private static readonly MutatorDescriptor s_addToSubtract = new("time.add-to-subtract", "time", "d.Add(t) → d.Subtract(t)") { Profile = MutatorProfile.Strong };
    private static readonly MutatorDescriptor s_subtractToAdd = new("time.subtract-to-add", "time", "d.Subtract(t) → d.Add(t)") { Profile = MutatorProfile.Strong };

    private static readonly HashSet<string> s_types = ["System.DateTime", "System.DateTimeOffset", "System.DateOnly", "System.TimeOnly", "System.TimeSpan"];

    private static readonly HashSet<string> s_addMethods =
    [
        "AddYears", "AddMonths", "AddDays", "AddHours", "AddMinutes", "AddSeconds", "AddMilliseconds", "AddMicroseconds", "AddTicks",
    ];

    public IReadOnlyList<MutatorDescriptor> Descriptors { get; } = [s_negate, s_addToSubtract, s_subtractToAdd];

    public IReadOnlyList<SyntaxKind> Kinds { get; } = [SyntaxKind.InvocationExpression];

    public bool RequiresTypeCheck => true;

    public void Mutate(SyntaxNode node, SemanticModel model, List<MutationCandidate> output, CancellationToken cancellationToken)
    {
        var invocation = (InvocationExpressionSyntax)node;
        if (invocation.Expression is not MemberAccessExpressionSyntax { Name: IdentifierNameSyntax name } access
            || invocation.ArgumentList.Arguments.Count != 1
            || !(s_addMethods.Contains(name.Identifier.ValueText) || name.Identifier.ValueText is "Add" or "Subtract")
            || model.GetSymbolInfo(invocation, cancellationToken).Symbol is not IMethodSymbol { IsStatic: false } method
            || !s_types.Contains(method.ContainingType.ToDisplayString()))
        {
            return;
        }

        ArgumentSyntax argument = invocation.ArgumentList.Arguments[0];
        switch (name.Identifier.ValueText)
        {
            case "Add":
                output.Add(new(invocation, Rename(invocation, access, "Subtract"), s_addToSubtract.Id, s_addToSubtract.Description));
                break;
            case "Subtract":
                output.Add(new(invocation, Rename(invocation, access, "Add"), s_subtractToAdd.Id, s_subtractToAdd.Description));
                break;
            default:
                ExpressionSyntax negated = argument.Expression is PrefixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.UnaryMinusExpression } minus
                    ? minus.Operand.WithoutTrivia()
                    : PrefixUnaryExpression(SyntaxKind.UnaryMinusExpression, ParenthesizedExpression(argument.Expression.WithoutTrivia()));
                InvocationExpressionSyntax replacement = invocation.WithArgumentList(
                    invocation.ArgumentList.WithArguments(SingletonSeparatedList(argument.WithExpression(negated)))).WithoutTrivia();
                output.Add(new(invocation, replacement, s_negate.Id, s_negate.Description));
                break;
        }
    }

    private static InvocationExpressionSyntax Rename(InvocationExpressionSyntax invocation, MemberAccessExpressionSyntax access, string name) =>
        invocation.WithExpression(access.WithName(IdentifierName(name).WithTriviaFrom(access.Name))).WithoutTrivia();
}
