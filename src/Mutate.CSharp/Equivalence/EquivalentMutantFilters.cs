using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using MutateNet.Core;
using MutateNet.CSharp.Mutators;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace MutateNet.CSharp.Equivalence;

/// <summary>
/// Recognises equivalent mutants: proposed changes that cannot change what the program does, so no test can kill
/// them. Each rule has an id (<c>equivalent.*</c>) and is sound by construction: it only fires when the original
/// and the mutant compute the same value with the same side effects and the same exceptions for every input. When
/// in doubt a rule keeps the mutant. Rules see a candidate after the generator's guards and type check passed.
/// </summary>
internal static class EquivalentMutantFilters
{
    private const string Group = "equivalent";

    private static readonly MutatorDescriptor s_constant = new("equivalent.constant-value", Group,
        "the mutant is a constant with the original's value and type (-0 → 0, 1 < 2 → 1 <= 2, a constant true condition → true)");

    private static readonly MutatorDescriptor s_arithmetic = new("equivalent.arithmetic-identity", Group,
        "x * 1 ↔ x / 1 on integers, float and double; x + 0 ↔ x - 0 on integers");

    private static readonly MutatorDescriptor s_shift = new("equivalent.shift-by-zero", Group,
        "<<, >> and >>> by 0 (or by a count the operand's width masks to 0) all leave x as it is");

    private static readonly MutatorDescriptor s_boundary = new("equivalent.unreachable-boundary", Group,
        "< ↔ <= and > ↔ >= against a constant the other operand's integer type cannot hold (b < 300 on a byte)");

    private static readonly MutatorDescriptor s_coalesce = new("equivalent.coalesce-null", Group,
        "a ?? null → a, and a ?? null → null ?? a");

    private static readonly MutatorDescriptor s_caseSwap = new("equivalent.case-swap-no-letters", Group,
        "ToUpper ↔ ToLower (and the Invariant pair) on a constant string of ASCII characters with no letters");

    private static readonly MutatorDescriptor s_trim = new("equivalent.trim-constant", Group,
        "Trim() → \"\" and TrimStart() ↔ TrimEnd() on a constant string for which both give the same text");

    private static readonly MutatorDescriptor s_singleElement = new("equivalent.single-element-linq", Group,
        "First ↔ Last, Min ↔ Max, MinBy ↔ MaxBy, OrderBy ↔ OrderByDescending, Order ↔ OrderDescending on a one-element array or collection expression");

    private static readonly MutatorDescriptor s_orderThenCount = new("equivalent.order-then-count", Group,
        "OrderBy ↔ OrderByDescending and Order ↔ OrderDescending by a built-in key, followed directly by Count(), LongCount() or Any()");

    private static readonly MutatorDescriptor s_redundantJump = new("equivalent.redundant-jump", Group,
        "removing a return;, yield break; or continue; that only skips to where control goes anyway (the last statement of an if branch that ends the body or loop body)");

    private static readonly MutatorDescriptor s_rounding = new("equivalent.round-integer", Group,
        "Math.Floor ↔ Math.Ceiling (and MathF) of a value that is an integer (int, long, ... converted to double, float or decimal)");

    /// <summary>Every filter, in the order the generator tries them.</summary>
    public static IReadOnlyList<MutatorDescriptor> Descriptors { get; } =
        [s_arithmetic, s_shift, s_boundary, s_coalesce, s_caseSwap, s_trim, s_singleElement, s_orderThenCount, s_rounding, s_redundantJump, s_constant];

    /// <summary>
    /// The id of the first enabled filter that proves <paramref name="candidate"/> equivalent to the original, or null
    /// when none does (the mutant is kept).
    /// </summary>
    public static string? Match(MutationCandidate candidate, SemanticModel model, Func<string, bool> isEnabled, CancellationToken cancellationToken)
    {
        if (candidate.Original is StatementSyntax statement)
        {
            return candidate.MutatorId is "statement.remove-return" or "statement.remove-continue" or "statement.remove-yield-break"
                && isEnabled(s_redundantJump.Id) && IsRedundantJump(statement)
                ? s_redundantJump.Id
                : null;
        }

        if (candidate.Original is not ExpressionSyntax original || candidate.Replacement is not ExpressionSyntax replacement)
        {
            return null;
        }

        MutatorDescriptor? rule = candidate.MutatorId switch
        {
            "arith.mul-to-div" or "arith.div-to-mul" or "arith.plus-to-minus" or "arith.minus-to-plus" => s_arithmetic,
            "bit.shl-to-shr" or "bit.shl-to-ushr" or "bit.shr-to-shl" or "bit.shr-to-ushr" or "bit.ushr-to-shl" or "bit.ushr-to-shr" => s_shift,
            "rel.lt-to-le" or "rel.le-to-lt" or "rel.gt-to-ge" or "rel.ge-to-gt" => s_boundary,
            "null.coalesce-left" or "null.coalesce-swap" => s_coalesce,
            "string.toupper-to-tolower" or "string.tolower-to-toupper"
                or "string.toupperinvariant-to-tolowerinvariant" or "string.tolowerinvariant-to-toupperinvariant" => s_caseSwap,
            "string.trim-to-empty" or "string.trimstart-to-trimend" or "string.trimend-to-trimstart" => s_trim,
            "math.floor-to-ceiling" or "math.ceiling-to-floor" => s_rounding,
            _ => null,
        };

        if (rule is not null && isEnabled(rule.Id) && Proves(rule, candidate.MutatorId, original, model, cancellationToken))
        {
            return rule.Id;
        }

        if (candidate.MutatorId.StartsWith("linq.", StringComparison.Ordinal))
        {
            if (isEnabled(s_singleElement.Id) && IsSingleElementSwap(candidate.MutatorId, original, model, cancellationToken))
            {
                return s_singleElement.Id;
            }

            if (isEnabled(s_orderThenCount.Id) && IsOrderThenCount(candidate.MutatorId, original, model, cancellationToken))
            {
                return s_orderThenCount.Id;
            }
        }

        return isEnabled(s_constant.Id) && HasSameConstantValue(original, replacement, model, cancellationToken) ? s_constant.Id : null;
    }

    private static bool Proves(MutatorDescriptor rule, string mutatorId, ExpressionSyntax original, SemanticModel model, CancellationToken cancellationToken)
    {
        if (rule == s_arithmetic)
        {
            return IsArithmeticIdentity(mutatorId, original, model, cancellationToken);
        }

        if (rule == s_shift)
        {
            return IsShiftByZero(original, model, cancellationToken);
        }

        if (rule == s_boundary)
        {
            return IsUnreachableBoundary(original, model, cancellationToken);
        }

        if (rule == s_coalesce)
        {
            return original is BinaryExpressionSyntax { RawKind: (int)SyntaxKind.CoalesceExpression } coalesce
                && Unparenthesize(coalesce.Right).IsKind(SyntaxKind.NullLiteralExpression);
        }

        if (rule == s_caseSwap)
        {
            return ConstantReceiver(original, model, cancellationToken) is { } text
                && text.All(c => char.IsAscii(c) && !char.IsAsciiLetter(c));
        }

        if (rule == s_trim)
        {
            return original is InvocationExpressionSyntax { ArgumentList.Arguments.Count: 0 }
                && ConstantReceiver(original, model, cancellationToken) is { } text
                && (mutatorId == "string.trim-to-empty" ? text.Trim().Length == 0 : string.Equals(text.TrimStart(), text.TrimEnd(), StringComparison.Ordinal));
        }

        return rule == s_rounding && IsIntegerRounding(original, model, cancellationToken);
    }

    /// <summary>
    /// x * 1 ↔ x / 1 (integers, float, double: both are exactly x, never overflow and never throw) and x + 0 ↔ x - 0
    /// (integers only: on floating point -0.0 + 0 is +0.0 but -0.0 - 0 is -0.0). The constant must be on the right:
    /// 1 * x → 1 / x is a real change. Decimal is left out because x / 1 can change its scale (1.50m / 1 is 1.5m).
    /// </summary>
    private static bool IsArithmeticIdentity(string mutatorId, ExpressionSyntax original, SemanticModel model, CancellationToken cancellationToken)
    {
        if (original is not BinaryExpressionSyntax binary || !IsBuiltInOperator(binary, model, cancellationToken))
        {
            return false;
        }

        SpecialType type = model.GetTypeInfo(binary, cancellationToken).Type?.SpecialType ?? SpecialType.None;
        Optional<object?> right = model.GetConstantValue(binary.Right, cancellationToken);
        if (!right.HasValue)
        {
            return false;
        }

        return mutatorId is "arith.mul-to-div" or "arith.div-to-mul"
            ? IsExactly(right.Value, 1) && (IsInteger(type) || type is SpecialType.System_Single or SpecialType.System_Double)
            : IsExactly(right.Value, 0) && IsInteger(type);
    }

    /// <summary>A shift whose count is a constant the operand's width masks to 0 (count &amp; 31 for 32-bit, &amp; 63 for 64-bit) is x itself, whichever way it shifts.</summary>
    private static bool IsShiftByZero(ExpressionSyntax original, SemanticModel model, CancellationToken cancellationToken)
    {
        if (original is not BinaryExpressionSyntax binary || !IsBuiltInOperator(binary, model, cancellationToken))
        {
            return false;
        }

        int mask = model.GetTypeInfo(binary, cancellationToken).Type?.SpecialType switch
        {
            SpecialType.System_Int32 or SpecialType.System_UInt32 => 31,
            SpecialType.System_Int64 or SpecialType.System_UInt64 => 63,
            _ => -1, // nint's width depends on the platform
        };
        Optional<object?> count = model.GetConstantValue(binary.Right, cancellationToken);
        return mask > 0 && count.HasValue && ToDecimal(count.Value) is { } value && ((long)value & mask) == 0;
    }

    /// <summary>
    /// x &lt; c and x &lt;= c (likewise &gt; and &gt;=, either side) differ only when x == c. When c is an integer
    /// constant outside the range of x's own integer type, x can never equal it, so the swap changes nothing.
    /// </summary>
    private static bool IsUnreachableBoundary(ExpressionSyntax original, SemanticModel model, CancellationToken cancellationToken)
    {
        if (original is not BinaryExpressionSyntax binary || !IsBuiltInOperator(binary, model, cancellationToken))
        {
            return false;
        }

        Optional<object?> left = model.GetConstantValue(binary.Left, cancellationToken);
        Optional<object?> right = model.GetConstantValue(binary.Right, cancellationToken);
        if (left.HasValue == right.HasValue)
        {
            return false; // no constant, or two (the constant-value filter covers those)
        }

        (ExpressionSyntax other, object? constant) = left.HasValue ? (binary.Right, left.Value) : (binary.Left, right.Value);
        if (constant is not (sbyte or byte or short or ushort or int or uint or long or ulong or char) || ToDecimal(constant) is not { } value)
        {
            return false;
        }

        return model.GetTypeInfo(other, cancellationToken).Type?.SpecialType switch
        {
            SpecialType.System_SByte => value is < sbyte.MinValue or > sbyte.MaxValue,
            SpecialType.System_Byte => value is < byte.MinValue or > byte.MaxValue,
            SpecialType.System_Int16 => value is < short.MinValue or > short.MaxValue,
            SpecialType.System_UInt16 => value is < ushort.MinValue or > ushort.MaxValue,
            SpecialType.System_Char => value is < char.MinValue or > char.MaxValue,
            SpecialType.System_Int32 => value is < int.MinValue or > int.MaxValue,
            SpecialType.System_UInt32 => value is < uint.MinValue or > uint.MaxValue,
            SpecialType.System_Int64 => value is < long.MinValue or > long.MaxValue,
            SpecialType.System_UInt64 => value is < ulong.MinValue or > ulong.MaxValue,
            _ => false,
        };
    }

    /// <summary>
    /// Math.Floor(v) and Math.Ceiling(v) are equal when v holds an integer: an integer-typed value, converted
    /// implicitly or by a cast to double, float or decimal (a large long rounds to a double that is still an integer).
    /// </summary>
    private static bool IsIntegerRounding(ExpressionSyntax original, SemanticModel model, CancellationToken cancellationToken)
    {
        if (original is not InvocationExpressionSyntax { ArgumentList.Arguments: [{ Expression: var argument }] })
        {
            return false;
        }

        ExpressionSyntax value = argument;
        while (true)
        {
            value = Unparenthesize(value);
            if (IsInteger(model.GetTypeInfo(value, cancellationToken).Type?.SpecialType ?? SpecialType.None))
            {
                return true;
            }

            if (value is CastExpressionSyntax cast
                && model.GetTypeInfo(cast, cancellationToken).Type?.SpecialType is SpecialType.System_Double or SpecialType.System_Single or SpecialType.System_Decimal)
            {
                value = cast.Expression;
                continue;
            }

            return false;
        }
    }

    /// <summary>
    /// On a sequence of exactly one element, First and Last (with or without a predicate) pick the same element,
    /// Min and Max (and MinBy and MaxBy) return it, and either ordering yields it alone: each runs the same
    /// delegates on the same element. The receiver must be written as a one-element array or collection expression.
    /// </summary>
    private static bool IsSingleElementSwap(string mutatorId, ExpressionSyntax original, SemanticModel model, CancellationToken cancellationToken)
    {
        if (mutatorId is not ("linq.first-to-last" or "linq.last-to-first" or "linq.firstordefault-to-lastordefault" or "linq.lastordefault-to-firstordefault"
                or "linq.min-to-max" or "linq.max-to-min" or "linq.minby-to-maxby" or "linq.maxby-to-minby"
                or "linq.orderby-to-orderbydescending" or "linq.orderbydescending-to-orderby" or "linq.order-to-orderdescending" or "linq.orderdescending-to-order")
            || original is not InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax access } invocation
            || !IsEnumerableMethod(invocation, model, cancellationToken))
        {
            return false;
        }

        return Unparenthesize(access.Expression) switch
        {
            ArrayCreationExpressionSyntax { Initializer.Expressions.Count: 1, Type.RankSpecifiers.Count: 1 } array =>
                array.Type.RankSpecifiers[0].Rank == 1,
            ImplicitArrayCreationExpressionSyntax { Initializer.Expressions.Count: 1, Commas.Count: 0 } => true,
            CollectionExpressionSyntax { Elements: [ExpressionElementSyntax] } => true,
            _ => false,
        };
    }

    /// <summary>
    /// Count(), LongCount() and Any() without a predicate do not depend on order. The ordering calls its key
    /// selector on the same elements in the same (source) order both ways; the keys must be of a built-in type
    /// compared by the default comparer, whose comparisons cannot throw or have side effects.
    /// </summary>
    private static bool IsOrderThenCount(string mutatorId, ExpressionSyntax original, SemanticModel model, CancellationToken cancellationToken)
    {
        if (mutatorId is not ("linq.orderby-to-orderbydescending" or "linq.orderbydescending-to-orderby"
                or "linq.order-to-orderdescending" or "linq.orderdescending-to-order")
            || original is not InvocationExpressionSyntax invocation
            || invocation.Parent is not MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Count" or "LongCount" or "Any" } next
            || next.Expression != invocation
            || next.Parent is not InvocationExpressionSyntax { ArgumentList.Arguments.Count: 0 } terminal
            || !IsEnumerableMethod(terminal, model, cancellationToken)
            || !IsEnumerableMethod(invocation, model, cancellationToken)
            || model.GetSymbolInfo(invocation, cancellationToken).Symbol is not IMethodSymbol method)
        {
            return false;
        }

        // OrderBy(keySelector) or Order(): one more argument would be a comparer.
        IMethodSymbol definition = method.ReducedFrom ?? method;
        bool keyed = mutatorId.StartsWith("linq.orderby", StringComparison.Ordinal);
        if (definition.Parameters.Length != (keyed ? 2 : 1) || method.TypeArguments.Length != (keyed ? 2 : 1))
        {
            return false;
        }

        return HasBuiltInComparison(method.TypeArguments[^1]);
    }

    /// <summary>
    /// A <c>return;</c> or <c>yield break;</c> after which the body ends anyway, or a <c>continue;</c> after which the
    /// loop body ends anyway: from the statement up to the body (or the loop) there are only blocks it ends and if or
    /// else branches it ends. A try, using, lock or switch on the way keeps the mutant.
    /// </summary>
    private static bool IsRedundantJump(StatementSyntax statement)
    {
        bool isContinue = statement is ContinueStatementSyntax;
        SyntaxNode current = statement;
        while (true)
        {
            switch (current.Parent)
            {
                case BlockSyntax block when block.Statements.Count > 0 && block.Statements[^1] == current:
                    current = block;
                    break;
                case IfStatementSyntax ifStatement when ifStatement.Statement == current:
                    current = ifStatement;
                    break;
                case ElseClauseSyntax { Parent: IfStatementSyntax ifStatement }:
                    current = ifStatement;
                    break;
                case WhileStatementSyntax or DoStatementSyntax or ForStatementSyntax or CommonForEachStatementSyntax:
                    return isContinue;
                case BaseMethodDeclarationSyntax or AccessorDeclarationSyntax or LocalFunctionStatementSyntax or AnonymousFunctionExpressionSyntax:
                    return !isContinue && current is BlockSyntax;
                default:
                    return false;
            }
        }
    }

    /// <summary>
    /// The semantic-model check: the original is a constant, and the mutant, bound where the original stands, is a
    /// constant of the same type with the same value (bit for bit for floating point, so -0.0 and 0.0 differ).
    /// </summary>
    private static bool HasSameConstantValue(ExpressionSyntax original, ExpressionSyntax replacement, SemanticModel model, CancellationToken cancellationToken)
    {
        Optional<object?> before = model.GetConstantValue(original, cancellationToken);
        if (!before.HasValue || before.Value is null)
        {
            return false;
        }

        Optional<object?> after = SpeculativeConstantValue(original, replacement, model, cancellationToken);
        return after.HasValue && after.Value is not null && SameConstant(before.Value, after.Value);
    }

    private static Optional<object?> SpeculativeConstantValue(ExpressionSyntax original, ExpressionSyntax replacement, SemanticModel model, CancellationToken cancellationToken)
    {
        int position = original.SpanStart;
        ExpressionSyntax value = ParenthesizedExpression(replacement.WithoutTrivia());

        // A statement where statements can stand (method and accessor bodies, lambdas with blocks), else an
        // initializer (fields, properties, parameters) or an expression body.
        LocalDeclarationStatementSyntax statement = LocalDeclarationStatement(VariableDeclaration(
            IdentifierName("var"),
            [VariableDeclarator(Identifier("__mutateEquivalent")).WithInitializer(EqualsValueClause(value))]));
        if (original.FirstAncestorOrSelf<BlockSyntax>() is not null
            && model.TryGetSpeculativeSemanticModel(position, statement, out SemanticModel? speculative))
        {
            return speculative.GetConstantValue(statement.Declaration.Variables[0].Initializer!.Value, cancellationToken);
        }

        EqualsValueClauseSyntax initializer = EqualsValueClause(value);
        if (model.TryGetSpeculativeSemanticModel(position, initializer, out speculative))
        {
            return speculative.GetConstantValue(initializer.Value, cancellationToken);
        }

        ArrowExpressionClauseSyntax arrow = ArrowExpressionClause(value);
        return model.TryGetSpeculativeSemanticModel(position, arrow, out speculative)
            ? speculative.GetConstantValue(arrow.Expression, cancellationToken)
            : default;
    }

    private static bool SameConstant(object before, object after)
    {
        if (before.GetType() != after.GetType())
        {
            return false;
        }

        return before switch
        {
            double d => BitConverter.DoubleToInt64Bits(d) == BitConverter.DoubleToInt64Bits((double)after),
            float f => BitConverter.SingleToInt32Bits(f) == BitConverter.SingleToInt32Bits((float)after),
            decimal m => decimal.GetBits(m).AsSpan().SequenceEqual(decimal.GetBits((decimal)after)), // 1.0m and 1.00m differ
            string s => string.Equals(s, (string)after, StringComparison.Ordinal),
            _ => before.Equals(after),
        };
    }

    /// <summary>The value of the string the call is made on, when it is a constant.</summary>
    private static string? ConstantReceiver(ExpressionSyntax original, SemanticModel model, CancellationToken cancellationToken) =>
        original is InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax access }
            && model.GetConstantValue(access.Expression, cancellationToken) is { HasValue: true, Value: string text }
            ? text
            : null;

    /// <summary>True when the operator is the language's own (not a user-defined one, whose meaning is unknown).</summary>
    private static bool IsBuiltInOperator(BinaryExpressionSyntax binary, SemanticModel model, CancellationToken cancellationToken) =>
        model.GetSymbolInfo(binary, cancellationToken).Symbol is IMethodSymbol { MethodKind: MethodKind.BuiltinOperator };

    /// <summary>True for a method of System.Linq.Enumerable (not Queryable, whose provider may treat the calls differently).</summary>
    private static bool IsEnumerableMethod(InvocationExpressionSyntax invocation, SemanticModel model, CancellationToken cancellationToken)
    {
        if (model.GetSymbolInfo(invocation, cancellationToken).Symbol is not IMethodSymbol method)
        {
            return false;
        }

        for (INamedTypeSymbol? type = (method.ReducedFrom ?? method).ContainingType; type is not null; type = type.ContainingType)
        {
            if (type.Name == "Enumerable" && type.ContainingNamespace?.ToDisplayString() == "System.Linq")
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Types whose default comparison is built in: numbers, char, bool, string, DateTime, enums, and nullable forms of them.</summary>
    private static bool HasBuiltInComparison(ITypeSymbol type)
    {
        if (type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T, TypeArguments: [var underlying] })
        {
            type = underlying;
        }

        return type.TypeKind == TypeKind.Enum || type.SpecialType is SpecialType.System_Boolean or SpecialType.System_Char
            or SpecialType.System_SByte or SpecialType.System_Byte or SpecialType.System_Int16 or SpecialType.System_UInt16
            or SpecialType.System_Int32 or SpecialType.System_UInt32 or SpecialType.System_Int64 or SpecialType.System_UInt64
            or SpecialType.System_Single or SpecialType.System_Double or SpecialType.System_Decimal
            or SpecialType.System_String or SpecialType.System_DateTime;
    }

    private static bool IsInteger(SpecialType type) => type is SpecialType.System_SByte or SpecialType.System_Byte
        or SpecialType.System_Int16 or SpecialType.System_UInt16 or SpecialType.System_Char
        or SpecialType.System_Int32 or SpecialType.System_UInt32 or SpecialType.System_Int64 or SpecialType.System_UInt64;

    private static decimal? ToDecimal(object? value) => value switch
    {
        sbyte v => v,
        byte v => v,
        short v => v,
        ushort v => v,
        char v => v,
        int v => v,
        uint v => v,
        long v => v,
        ulong v => v,
        _ => null, // floating point is compared exactly by the callers that accept it
    };

    private static bool IsExactly(object? value, int expected) => value switch
    {
        float v => v == expected,
        double v => v == expected,
        _ => ToDecimal(value) == expected,
    };

    private static ExpressionSyntax Unparenthesize(ExpressionSyntax expression)
    {
        while (expression is ParenthesizedExpressionSyntax parenthesized)
        {
            expression = parenthesized.Expression;
        }

        return expression;
    }
}
