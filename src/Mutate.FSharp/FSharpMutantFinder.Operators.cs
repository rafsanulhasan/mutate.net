using System.Globalization;
using FSharp.Compiler.Symbols;
using FSharp.Compiler.Syntax;
using Microsoft.FSharp.Collections;
using Range = FSharp.Compiler.Text.Range;

namespace MutateNet.FSharp;

/// <summary>Operators, conditions, literals and collection expressions.</summary>
internal sealed partial class FSharpMutantFinder
{
    private void BinaryOperator(SynExpr.App app, string name, SynExpr left, SynExpr right, Range operatorRange, bool once)
    {
        if (!FSharpMutators.Binary.TryGetValue(name, out (string Symbol, (string Id, string To)[] Targets) binary))
        {
            return;
        }

        FSharpFunctionUse? use = _symbols.Function(operatorRange);
        FSharpType? leftType = use?.TypeArgument(0);
        if (name == "op_Addition" && (FSharpTypes.IsString(leftType) || IsStringy(left) || IsStringy(right)))
        {
            return; // "a" + b concatenates; there is no string minus
        }

        if (name is "op_Multiply" or "op_Division" or "op_Modulus" && (FSharpTypes.HasMeasure(leftType) || FSharpTypes.HasMeasure(use?.TypeArgument(1))))
        {
            return; // m * s and m / s have different types
        }

        if (name == "op_Subtraction" && FSharpTypes.Name(leftType) is "System.DateTime" or "System.DateTimeOffset" && FSharpTypes.Name(use?.TypeArgument(1)) == FSharpTypes.Name(leftType))
        {
            return; // two dates have a difference and no sum
        }

        bool ordered = FSharpTypes.IsOrdered(leftType);
        string leftText = Text(left.Range);
        string rightText = Text(right.Range);
        string symbol = Text(operatorRange);
        foreach ((string id, string to) in binary.Targets)
        {
            // = and <> work on everything; an ordering makes sense on numbers, dates and enums only, as for C#.
            if (id.StartsWith("eq.", StringComparison.Ordinal) && to is not ("=" or "<>") && !ordered)
            {
                continue;
            }

            string replacement = Edited(app.Range, operatorRange, to);
            if (to == "&&" && left is SynExpr.App { funcExpr: SynExpr.App { isInfix: true } chained } && OperatorName(chained.funcExpr) == name)
            {
                // a || b || c: without the parentheses && would take b from the left side.
                replacement = $"({leftText}){replacement[leftText.Length..]}";
            }

            // Over several lines the operator is changed in place: no other swap changes the precedence of the whole.
            string code = IsOneLine(app.Range) ? $"({leftText}) {to} ({rightText})" : replacement;
            Add(app.Range, id, code, replacement, once, description: $"{symbol} → {to}");
        }

        if (name == "op_ExclusiveOr")
        {
            Add(app.Range, "bit.xor-to-not", $"~~~({Text(app.Range)})", null, once);
        }
    }

    private void PrefixOperator(SynExpr.App app, string name, bool once)
    {
        string operand = Text(app.argExpr.Range);
        switch (name)
        {
            case "op_UnaryNegation":
                Add(app.Range, "unary.remove-negate", $"({operand})", operand, once);
                break;
            case "op_UnaryPlus":
                Add(app.Range, "unary.plus-to-minus", $"-({operand})", $"-{operand}", once);
                break;
            case "op_LogicalNot":
                Add(app.Range, "unary.remove-bitwise-not", $"({operand})", operand, once);
                break;
        }
    }

    private static bool IsStringy(SynExpr expression) => expression switch
    {
        SynExpr.Const { constant: SynConst.String } => true,
        SynExpr.InterpolatedString => true,
        SynExpr.Paren paren => IsStringy(paren.expr),
        SynExpr.Typed typed => IsStringy(typed.expr),
        SynExpr.App { funcExpr: SynExpr.App { isInfix: true } inner } app when OperatorName(inner.funcExpr) == "op_Addition" => IsStringy(inner.argExpr) || IsStringy(app.argExpr),
        SynExpr.App { isInfix: false } app when LastName(app.funcExpr) is { } name && s_stringFunctions.Contains(name) => true,
        _ => false,
    };

    private void Condition(SynExpr condition, bool once)
    {
        if (Unparenthesize(condition) is SynExpr.Const { constant: SynConst.Bool })
        {
            return;
        }

        Add(condition.Range, "conditional.to-true", "true", null, once);
        Add(condition.Range, "conditional.to-false", "false", null, once);
        if (Unparenthesize(condition) is not SynExpr.App { isInfix: false, funcExpr: SynExpr.Ident { ident.idText: "not" } })
        {
            // not x already gets "x" from logic.remove-not.
            Add(condition.Range, "conditional.negate", $"not ({Text(condition.Range)})", null, once);
        }
    }

    private void Collection(SynExpr collection, bool isArray, bool isEmpty, bool once)
    {
        if (_skipped.Contains(collection))
        {
            return;
        }

        if (isEmpty)
        {
            string one = isArray ? $"[| {FSharpMutators.Default} |]" : $"[ {FSharpMutators.Default} ]";
            Add(collection.Range, isArray ? "collection.empty-array-to-default" : "collection.empty-list-to-default", one, null, once);
        }
        else
        {
            Add(collection.Range, isArray ? "collection.array-to-empty" : "collection.list-to-empty", isArray ? "[||]" : "[]", null, once);
        }
    }

    private void InterpolatedString(SynExpr.InterpolatedString interpolated, bool once)
    {
        Range range = interpolated.Range;
        if (!IsOneLine(range))
        {
            _multiLineStrings.Add((range.StartLine, range.EndLine));
        }

        if (!_skipped.Contains(interpolated))
        {
            Add(range, "string.interpolated-to-empty", "\"\"", null, once);
        }

        bool outer = _inHole;
        _inHole = true;
        foreach (SynInterpolatedStringPart.FillExpr hole in interpolated.contents.OfType<SynInterpolatedStringPart.FillExpr>())
        {
            // {x,10}: the second part is the alignment, which must stay a constant.
            SynExpr value = hole.fillExpr is SynExpr.Tuple { exprs: { IsEmpty: false } parts } ? parts.Head : hole.fillExpr;
            InPlainCode(() => Expression(value, once));
        }

        _inHole = outer;
    }

    private void Constant(SynExpr.Const constant, bool once)
    {
        if (constant.constant is SynConst.String && !IsOneLine(constant.Range))
        {
            _multiLineStrings.Add((constant.Range.StartLine, constant.Range.EndLine));
        }

        if (_skipped.Contains(constant))
        {
            return;
        }

        switch (constant.constant)
        {
            case SynConst.Bool b:
                Add(constant.Range, b.Item ? "bool.true-to-false" : "bool.false-to-true", b.Item ? "false" : "true", null, once);
                break;
            case SynConst.String s when s.synStringKind.IsRegular || s.synStringKind.IsVerbatim || s.synStringKind.IsTripleQuote:
                Add(constant.Range, s.text.Length == 0 ? "string.empty-to-filled" : "string.to-empty", s.text.Length == 0 ? $"\"{FSharpMutators.FillText}\"" : "\"\"", null, once);
                break;
            default:
                Number(constant, once);
                break;
        }
    }

    private void Number(SynExpr.Const constant, bool once)
    {
        if (NumberLiteral.Of(constant.constant) is not { } number)
        {
            return;
        }

        string text = Text(constant.Range);
        string to = number.Write(number.Value == 0 ? 1 : 0);
        Add(constant.Range, number.Value == 0 ? "number.zero-to-one" : "number.to-zero", to, null, once, description: $"{text} → {to}");
        if (number.Value == 0)
        {
            return;
        }

        if (number.Next is { } next)
        {
            Add(constant.Range, "constant.increment", next < 0 ? $"({number.Write(next)})" : number.Write(next), number.Write(next), once);
        }

        if (text.StartsWith('-'))
        {
            // -1 is one literal in F#; the smallest value has no positive twin.
            if (number.HasOpposite)
            {
                Add(constant.Range, "unary.remove-negate", text[1..], null, once);
            }
        }
        else if (number.IsSigned)
        {
            Add(constant.Range, "constant.negate", $"(-{text})", $"-{text}", once);
        }
    }

    /// <summary>A number literal: its value and how its type is written.</summary>
    private readonly record struct NumberLiteral(decimal Value, string Suffix, bool IsFloat, decimal Minimum, decimal Maximum)
    {
        public bool IsSigned => Minimum < 0;

        public bool HasOpposite => -Value <= Maximum;

        /// <summary>False when only the sign of <see cref="Value"/> is right: the number does not fit a decimal.</summary>
        public bool IsExact { get; init; } = true;

        /// <summary>The value plus one, or null when it does not fit the type.</summary>
        public decimal? Next => IsExact && Value < Maximum ? Value + 1 : null;

        public string Write(decimal value)
        {
            string text = value.ToString(CultureInfo.InvariantCulture);
            return (IsFloat && !text.Contains('.', StringComparison.Ordinal) ? text + ".0" : text) + Suffix;
        }

        public static NumberLiteral? Of(SynConst constant) => constant switch
        {
            SynConst.Int32 v => new(v.Item, "", false, int.MinValue, int.MaxValue),
            SynConst.Int64 v => new(v.Item, "L", false, long.MinValue, long.MaxValue),
            SynConst.Double v => Float(v.Item, ""),
            SynConst.Single v => Float(v.Item, "f"),
            SynConst.Decimal v => new(v.Item, "M", false, decimal.MinValue, decimal.MaxValue - 1),
            SynConst.Byte v => new(v.Item, "uy", false, byte.MinValue, byte.MaxValue),
            SynConst.SByte v => new(v.Item, "y", false, sbyte.MinValue, sbyte.MaxValue),
            SynConst.Int16 v => new(v.Item, "s", false, short.MinValue, short.MaxValue),
            SynConst.UInt16 v => new(v.Item, "us", false, ushort.MinValue, ushort.MaxValue),
            SynConst.UInt32 v => new(v.Item, "u", false, uint.MinValue, uint.MaxValue),
            SynConst.UInt64 v => new(v.Item, "UL", false, ulong.MinValue, ulong.MaxValue),
            _ => null,
        };

        // A value too large or too small for decimal has no exact "plus one", so that change is off.
        private static NumberLiteral Float(double value, string suffix) =>
            value != 0 && (!double.IsFinite(value) || Math.Abs(value) is > 1e15 or < 1e-9)
                ? new(value < 0 ? -1 : 1, suffix, true, -1, 1) { IsExact = false }
                : new((decimal)value, suffix, true, decimal.MinValue, decimal.MaxValue - 1);
    }

    private void NamedArguments(SynExpr argument)
    {
        foreach (SynExpr item in Arguments(argument))
        {
            if (NamedArgument(item) is not null)
            {
                _skipped.Add(item);
            }
        }
    }

    /// <summary>The arguments of a method call: <c>(a, b)</c>, <c>(a)</c>, <c>()</c> or <c>a</c>.</summary>
    private static IReadOnlyList<SynExpr> Arguments(SynExpr argument) => argument switch
    {
        SynExpr.Const { constant: var constant } when constant.IsUnit => [],
        SynExpr.Paren { expr: SynExpr.Tuple { isStruct: false } tuple } => [.. tuple.exprs],
        SynExpr.Paren { expr: SynExpr.Const { constant: var constant } } when constant.IsUnit => [],
        SynExpr.Paren paren => [paren.expr],
        _ => [argument],
    };

    /// <summary>For <c>name = value</c> (or <c>?name = value</c>): the name.</summary>
    private static Ident? NamedArgument(SynExpr item) =>
        item is SynExpr.App { funcExpr: SynExpr.App { isInfix: true } inner } && OperatorName(inner.funcExpr) == "op_Equality"
            ? inner.argExpr switch
            {
                SynExpr.Ident ident => ident.ident,
                SynExpr.LongIdent { isOptional: true } longIdent => LastIdent(longIdent),
                _ => null,
            }
            : null;
}
