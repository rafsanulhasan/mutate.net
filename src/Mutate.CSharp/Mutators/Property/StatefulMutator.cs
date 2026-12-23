using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using MutateNet.Core;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace MutateNet.CSharp.Mutators.Property;

/// <summary>
/// For model-based (stateful) tests: changes that show only after several operations. A list grows or shrinks at the
/// other end, and a dictionary keeps the first value of a key instead of the last.
/// </summary>
internal sealed class StatefulMutator : IMutator
{
    private static readonly MutatorDescriptor s_end = PropertyMutator.Descriptor("stateful.other-end", "add or remove at the other end of a list: Add(x) ↔ Insert(0, x), RemoveAt(0) → RemoveAt(Count - 1), AddFirst ↔ AddLast");
    private static readonly MutatorDescriptor s_first = PropertyMutator.Descriptor("stateful.keep-first-value", "d[key] = value → d.TryAdd(key, value): a second write to a key is lost");

    private static readonly Dictionary<string, string> s_linkedList = new(StringComparer.Ordinal)
    {
        ["AddFirst"] = "AddLast", ["AddLast"] = "AddFirst", ["RemoveFirst"] = "RemoveLast", ["RemoveLast"] = "RemoveFirst",
    };

    public IReadOnlyList<MutatorDescriptor> Descriptors { get; } = [s_end, s_first];

    public IReadOnlyList<SyntaxKind> Kinds { get; } = [SyntaxKind.ExpressionStatement, SyntaxKind.InvocationExpression];

    public bool RequiresTypeCheck => true;

    public void Mutate(SyntaxNode node, SemanticModel model, List<MutationCandidate> output, CancellationToken cancellationToken)
    {
        switch (node)
        {
            case ExpressionStatementSyntax { Expression: AssignmentExpressionSyntax { Left: ElementAccessExpressionSyntax { ArgumentList.Arguments: [{ RefKindKeyword.RawKind: 0 } key] } access } assignment }
                when assignment.IsKind(SyntaxKind.SimpleAssignmentExpression):
                if (model.GetTypeInfo(access.Expression, cancellationToken).Type is { } type
                    && PropertyMutator.MetadataName(type) is "System.Collections.Generic.Dictionary`2" or "System.Collections.Concurrent.ConcurrentDictionary`2"
                    && type.GetMembers("TryAdd").Length > 0)
                {
                    StatementSyntax replacement = ExpressionStatement(Call(access.Expression, "TryAdd", key.Expression, assignment.Right));
                    output.Add(new(node, replacement, s_first.Id, s_first.Description));
                }

                break;

            case InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax list } invocation
                when model.GetSymbolInfo(invocation, cancellationToken).Symbol is IMethodSymbol { IsStatic: false } method:
                if (OtherEnd(list, method, invocation.ArgumentList.Arguments, model, cancellationToken) is { } other)
                {
                    output.Add(new(invocation, other, s_end.Id, s_end.Description));
                }

                break;
        }
    }

    private static InvocationExpressionSyntax? OtherEnd(MemberAccessExpressionSyntax access, IMethodSymbol method, SeparatedSyntaxList<ArgumentSyntax> arguments, SemanticModel model, CancellationToken cancellationToken)
    {
        if (arguments.Any(a => a.NameColon is not null) || model.GetTypeInfo(access.Expression, cancellationToken).Type is not { } type)
        {
            return null;
        }

        bool FirstIsZero() => model.GetConstantValue(arguments[0].Expression, cancellationToken) is { HasValue: true, Value: 0 };
        LiteralExpressionSyntax zero = LiteralExpression(SyntaxKind.NumericLiteralExpression, Literal(0));
        switch (PropertyMutator.MetadataName(type))
        {
            case "System.Collections.Generic.LinkedList`1" when s_linkedList.TryGetValue(method.Name, out string? swap):
                return InvocationExpression(access.WithName(IdentifierName(swap)).WithoutTrivia(), ArgumentList(arguments));
            case "System.Collections.Generic.List`1" or "System.Collections.Generic.IList`1" or "System.Collections.Immutable.ImmutableList`1" or "System.Collections.Immutable.ImmutableArray`1":
                return (method.Name, arguments.Count) switch
                {
                    ("Add", 1) => Call(access.Expression, "Insert", zero, arguments[0].Expression),
                    ("Insert", 2) when FirstIsZero() => Call(access.Expression, "Add", arguments[1].Expression),
                    ("RemoveAt", 1) when FirstIsZero() && access.Expression is IdentifierNameSyntax or MemberAccessExpressionSyntax =>
                        Call(access.Expression, "RemoveAt", BinaryExpression(
                            SyntaxKind.SubtractExpression,
                            MemberAccessExpression(SyntaxKind.SimpleMemberAccessExpression, access.Expression.WithoutTrivia(), IdentifierName(type.Name == "ImmutableArray" ? "Length" : "Count")),
                            LiteralExpression(SyntaxKind.NumericLiteralExpression, Literal(1)))),
                    _ => null,
                };
            default:
                return null;
        }
    }

    private static InvocationExpressionSyntax Call(ExpressionSyntax receiver, string method, params ExpressionSyntax[] arguments) =>
        InvocationExpression(
            MemberAccessExpression(SyntaxKind.SimpleMemberAccessExpression, receiver.WithoutTrivia(), IdentifierName(method)),
            ArgumentList(SeparatedList(arguments.Select(a => Argument(a.WithoutTrivia())))));
}
