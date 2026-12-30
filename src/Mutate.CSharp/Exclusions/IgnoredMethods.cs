using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using MutateNet.Core;

namespace MutateNet.CSharp.Exclusions;

/// <summary>
/// Which code is part of a call that <see cref="MutationFilter.IgnoreMethods"/> names: the call, its arguments, and a statement or a
/// block that does nothing else. The rules are those of Stryker.NET's <c>ignore-methods</c>.
/// </summary>
internal sealed class IgnoredMethods(IEnumerable<string> patterns)
{
    private readonly MethodPattern[] _patterns = [.. patterns.Select(p => new MethodPattern(p))];

    /// <summary>The pattern that leaves the code out; null when none does.</summary>
    public string? Find(SyntaxNode node) => _patterns.Length == 0 ? null : Find(node, up: true);

    private string? Find(SyntaxNode? node, bool up)
    {
        switch (node)
        {
            case null or MemberDeclarationSyntax:
                return null;
            case InvocationExpressionSyntax call:
                return Match(call.Expression)
                    ?? (call.Parent is MemberAccessExpressionSyntax { Parent: InvocationExpressionSyntax outer } ? Find(outer, up: false) : null)
                    ?? (up ? Find(call.Parent, up) : null);
            case ObjectCreationExpressionSyntax created:
                return Match(created.Type, ".ctor") ?? (up ? Find(created.Parent, up) : null);
            case ImplicitObjectCreationExpressionSyntax created:
                return (created.FirstAncestorOrSelf<VariableDeclarationSyntax>() is { } declared ? Match(declared.Type, ".ctor") : null) ?? (up ? Find(created.Parent, up) : null);
            case ConstructorInitializerSyntax initializer:
                return Match(initializer.ThisOrBaseKeyword.ValueText + ".ctor");
            case ConditionalAccessExpressionSyntax access:
                return Find(access.WhenNotNull, up: false) ?? (up ? Find(access.Parent, up) : null);
            case ConditionalExpressionSyntax choice:
                return (Find(choice.WhenTrue, up: false) is { } found && Find(choice.WhenFalse, up: false) is not null ? found : null) ?? (up ? Find(choice.Parent, up) : null);
            case ExpressionStatementSyntax statement:
                return Find(statement.Expression, up: false);
            case AssignmentExpressionSyntax assignment:
                return Find(assignment.Right, up: false) ?? (up ? Find(assignment.Parent, up) : null);
            case AwaitExpressionSyntax awaited:
                return Find(awaited.Expression, up: false) ?? (up ? Find(awaited.Parent, up) : null);
            case LocalDeclarationStatementSyntax local:
                return All(local.Declaration.Variables.Select(v => v.Initializer?.Value));
            case BlockSyntax { Statements.Count: > 0 } block when All(block.Statements) is { } whole:
                return whole;
            default:
                return up ? Find(node.Parent, up) : null;
        }
    }

    private string? All(IEnumerable<SyntaxNode?> nodes)
    {
        string?[] found = [.. nodes.Select(n => Find(n, up: false))];
        return found.Length > 0 && Array.TrueForAll(found, f => f is not null) ? found[0] : null;
    }

    private string? Match(SyntaxNode code, string suffix = "") => Match(string.Concat(code.DescendantTokens().Select(t => t.Text)) + suffix);

    private string? Match(string name) => _patterns.FirstOrDefault(p => p.IsMatch(name))?.Pattern;
}
