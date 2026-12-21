using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using MutateNet.Core;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace MutateNet.CSharp.Mutators;

/// <summary>
/// String calls replaced by part of what they do: <c>string.IsNullOrEmpty(s)</c> becomes only its null check or only its
/// empty check, <c>string.IsNullOrWhiteSpace(s)</c> also loses its white-space check, <c>s.Trim()</c> and
/// <c>s.Substring(i)</c> become <c>""</c>, and <c>s.ElementAt(i)</c> becomes <c>'\0'</c>.
/// </summary>
internal sealed class StringMethodMutator : IMutator
{
    private static readonly MutatorDescriptor s_nullCheck = new("string.isnullor-to-null-check", "string", "string.IsNullOrEmpty(s) → s is null");
    private static readonly MutatorDescriptor s_emptyCheck = new("string.isnullorempty-to-empty-check", "string", "string.IsNullOrEmpty(s) → s == \"\"");
    private static readonly MutatorDescriptor s_whiteSpaceToEmpty = new("string.isnullorwhitespace-to-isnullorempty", "string", "string.IsNullOrWhiteSpace(s) → string.IsNullOrEmpty(s)");
    private static readonly MutatorDescriptor s_whiteSpaceCheck = new("string.isnullorwhitespace-to-blank-check", "string", "string.IsNullOrWhiteSpace(s) → s?.Trim() == \"\"");
    private static readonly MutatorDescriptor s_trim = new("string.trim-to-empty", "string", "s.Trim() → \"\"");
    private static readonly MutatorDescriptor s_substring = new("string.substring-to-empty", "string", "s.Substring(i) → \"\"");
    private static readonly MutatorDescriptor s_elementAt = new("string.elementat-to-nul", "string", "s.ElementAt(i) → '\\0'");

    public IReadOnlyList<MutatorDescriptor> Descriptors { get; } =
        [s_nullCheck, s_emptyCheck, s_whiteSpaceToEmpty, s_whiteSpaceCheck, s_trim, s_substring, s_elementAt];

    public IReadOnlyList<SyntaxKind> Kinds { get; } = [SyntaxKind.InvocationExpression];

    public bool RequiresTypeCheck => true;

    public void Mutate(SyntaxNode node, SemanticModel model, List<MutationCandidate> output, CancellationToken cancellationToken)
    {
        var invocation = (InvocationExpressionSyntax)node;
        if (invocation.Expression is not MemberAccessExpressionSyntax { Name.Identifier.ValueText: var name } access
            || name is not ("IsNullOrEmpty" or "IsNullOrWhiteSpace" or "Trim" or "Substring" or "ElementAt" or "ElementAtOrDefault")
            || model.GetSymbolInfo(invocation, cancellationToken).Symbol is not IMethodSymbol method)
        {
            return;
        }

        switch (name)
        {
            case "IsNullOrEmpty" or "IsNullOrWhiteSpace" when IsStringMember(method) && invocation.ArgumentList.Arguments is [{ Expression: var value }]:
                ExpressionSyntax operand = value is IdentifierNameSyntax or MemberAccessExpressionSyntax
                    ? value.WithoutTrivia()
                    : ParenthesizedExpression(value.WithoutTrivia());
                IsPatternExpressionSyntax isNull = IsPatternExpression(
                    operand,
                    Token(SyntaxKind.IsKeyword).WithLeadingTrivia(Space).WithTrailingTrivia(Space),
                    ConstantPattern(LiteralExpression(SyntaxKind.NullLiteralExpression)));
                output.Add(new(node, ParenthesizedExpression(isNull), s_nullCheck.Id, s_nullCheck.Description));
                if (name == "IsNullOrEmpty")
                {
                    output.Add(new(node, ParenthesizedExpression(Equal(operand, EmptyString())), s_emptyCheck.Id, s_emptyCheck.Description));
                }
                else
                {
                    output.Add(new(node, invocation.WithExpression(access.WithName(IdentifierName("IsNullOrEmpty"))).WithoutTrivia(), s_whiteSpaceToEmpty.Id, s_whiteSpaceToEmpty.Description));
                    ExpressionSyntax trimmed = ConditionalAccessExpression(operand, InvocationExpression(MemberBindingExpression(IdentifierName("Trim"))));
                    output.Add(new(node, ParenthesizedExpression(Equal(trimmed, EmptyString())), s_whiteSpaceCheck.Id, s_whiteSpaceCheck.Description));
                }

                break;
            case "Trim" when IsStringMember(method):
                output.Add(new(node, EmptyString(), s_trim.Id, s_trim.Description));
                break;
            case "Substring" when IsStringMember(method):
                output.Add(new(node, EmptyString(), s_substring.Id, s_substring.Description));
                break;
            case "ElementAt" or "ElementAtOrDefault" when method.ReducedFrom is not null && IsString(model.GetTypeInfo(access.Expression, cancellationToken).Type):
                output.Add(new(node, LiteralExpression(SyntaxKind.CharacterLiteralExpression, Literal('\0')), s_elementAt.Id, s_elementAt.Description));
                break;
        }
    }

    private static BinaryExpressionSyntax Equal(ExpressionSyntax left, ExpressionSyntax right) =>
        BinaryExpression(SyntaxKind.EqualsExpression, left, Token(SyntaxKind.EqualsEqualsToken).WithLeadingTrivia(Space).WithTrailingTrivia(Space), right);

    private static LiteralExpressionSyntax EmptyString() => LiteralExpression(SyntaxKind.StringLiteralExpression, Literal(string.Empty));

    private static bool IsStringMember(IMethodSymbol method) => method.ContainingType.SpecialType == SpecialType.System_String;

    private static bool IsString(ITypeSymbol? type) => type?.SpecialType == SpecialType.System_String;
}
