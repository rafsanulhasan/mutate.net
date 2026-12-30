using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using MutateNet.Core;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace MutateNet.CSharp.Mutators;

/// <summary>
/// String literals emptied or filled, interpolated strings emptied, <c>string.Empty</c> filled. A text in a pattern has to stay a constant, so
/// the whole <c>is</c> expression, switch expression or switch statement around it is switched.
/// </summary>
internal sealed class StringMutator : IMutator
{
    /// <summary>The text used when an empty string is filled.</summary>
    public const string FillText = "mutate.net";

    private static readonly MutatorDescriptor s_toEmpty = new("string.to-empty", "string", "\"text\" → \"\"");
    private static readonly MutatorDescriptor s_emptyToFilled = new("string.empty-to-filled", "string", $"\"\" → \"{FillText}\"");
    private static readonly MutatorDescriptor s_interpolatedToEmpty = new("string.interpolated-to-empty", "string", "$\"...\" → \"\"");
    private static readonly MutatorDescriptor s_emptyFieldToFilled = new("string.empty-field-to-filled", "string", $"string.Empty → \"{FillText}\"");

    public IReadOnlyList<MutatorDescriptor> Descriptors { get; } = [s_toEmpty, s_emptyToFilled, s_interpolatedToEmpty, s_emptyFieldToFilled];

    public IReadOnlyList<SyntaxKind> Kinds { get; } =
        [SyntaxKind.StringLiteralExpression, SyntaxKind.InterpolatedStringExpression, SyntaxKind.SimpleMemberAccessExpression,
            SyntaxKind.IsPatternExpression, SyntaxKind.SwitchExpression, SyntaxKind.SwitchStatement];

    public void Mutate(SyntaxNode node, SemanticModel model, List<MutationCandidate> output, CancellationToken cancellationToken)
    {
        switch (node)
        {
            case LiteralExpressionSyntax literal:
                // Never a UTF-8 literal ("..."u8), a span of bytes: that is a syntax kind of its own.
                (ExpressionSyntax changed, MutatorDescriptor change) = Change(literal);
                output.Add(new(node, changed, change.Id, change.Description));
                break;

            case IsPatternExpressionSyntax isPattern:
                MutatePatterns(isPattern, [isPattern.Pattern], output);
                break;

            case SwitchExpressionSyntax choice:
                MutatePatterns(choice, [.. choice.Arms.Select(a => a.Pattern)], output);
                break;

            case SwitchStatementSyntax choice:
                MutatePatterns(choice, [.. choice.Sections.SelectMany(s => s.Labels).OfType<CasePatternSwitchLabelSyntax>().Select(l => l.Pattern)], output);
                break;

            case InterpolatedStringExpressionSyntax interpolated:
                // Interpolated strings can target handlers (loggers, StringBuilder.Append) or FormattableString:
                // those take an empty interpolated string, plain strings take "".
                if (interpolated.Contents.Count == 0)
                {
                    break;
                }

                ITypeSymbol? target = model.GetTypeInfo(interpolated, cancellationToken).ConvertedType;
                if (target is null || IsHandler(target))
                {
                    // A handler (StringBuilder.Append, loggers) is built in place from the literal itself: inside a
                    // conditional the string would no longer convert to it.
                    break;
                }

                ExpressionSyntax empty = target.SpecialType is SpecialType.System_String or SpecialType.System_Object
                    ? Literal(string.Empty).AsExpression()
                    : EmptyInterpolated(target);
                output.Add(new(node, empty, s_interpolatedToEmpty.Id, s_interpolatedToEmpty.Description));

                break;

            case MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Empty" } access:
                if (model.GetSymbolInfo(access, cancellationToken).Symbol is IFieldSymbol { ContainingType.SpecialType: SpecialType.System_String })
                {
                    output.Add(new(node, Literal(FillText).AsExpression(), s_emptyFieldToFilled.Id, s_emptyFieldToFilled.Description));
                }

                break;
        }
    }

    private static (ExpressionSyntax To, MutatorDescriptor Descriptor) Change(LiteralExpressionSyntax text) => text.Token.ValueText.Length == 0
        ? (Literal(FillText).AsExpression(), s_emptyToFilled)
        : (Literal(string.Empty).AsExpression(), s_toEmpty);

    private static void MutatePatterns(SyntaxNode site, PatternSyntax[] patterns, List<MutationCandidate> output)
    {
        LiteralExpressionSyntax[] texts = [.. patterns.SelectMany(p => p.DescendantNodesAndSelf()).OfType<ConstantPatternSyntax>()
            .Select(p => p.Expression).OfType<LiteralExpressionSyntax>().Where(l => l.IsKind(SyntaxKind.StringLiteralExpression))];
        // Two cases of a switch for the same text do not compile.
        HashSet<string> taken = site is IsPatternExpressionSyntax ? [] : [.. texts.Select(t => t.Token.ValueText)];
        if (site is SwitchStatementSyntax statement)
        {
            taken.UnionWith(statement.Sections.SelectMany(s => s.Labels).OfType<CaseSwitchLabelSyntax>().Select(l => (l.Value as LiteralExpressionSyntax)?.Token.ValueText).OfType<string>());
        }

        foreach (LiteralExpressionSyntax text in texts)
        {
            (ExpressionSyntax to, MutatorDescriptor descriptor) = Change(text);
            if (!taken.Contains(((LiteralExpressionSyntax)to).Token.ValueText))
            {
                output.Add(new(site, site.ReplaceNode(text, to.WithTriviaFrom(text)).WithoutTrivia(), descriptor.Id, descriptor.Description) { Part = (text, to) });
            }
        }
    }

    /// <summary>
    /// <c>$""</c> cast to the type the string converts to: a conditional of two interpolated strings is a string, which
    /// is no FormattableString.
    /// </summary>
    private static CastExpressionSyntax EmptyInterpolated(ITypeSymbol target) => CastExpression(
        ParseTypeName(target.WithNullableAnnotation(NullableAnnotation.NotAnnotated).ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)),
        InterpolatedStringExpression(Token(SyntaxKind.InterpolatedStringStartToken), Token(SyntaxKind.InterpolatedStringEndToken)));

    private static bool IsHandler(ITypeSymbol type) =>
        type.GetAttributes().Any(a => a.AttributeClass is { Name: "InterpolatedStringHandlerAttribute" });
}

internal static class LiteralExtensions
{
    public static LiteralExpressionSyntax AsExpression(this SyntaxToken token) =>
        LiteralExpression(SyntaxKind.StringLiteralExpression, token);
}
