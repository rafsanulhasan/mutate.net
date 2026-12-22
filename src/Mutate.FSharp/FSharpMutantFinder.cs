using System.Collections;
using System.Reflection;
using FSharp.Compiler.Syntax;
using Microsoft.FSharp.Collections;
using Microsoft.FSharp.Core;
using Range = FSharp.Compiler.Text.Range;

namespace MutateNet.FSharp;

/// <summary>
/// One change found in an F# file. <see cref="Start"/> and <see cref="End"/> are character offsets of the
/// original expression; <see cref="Code"/> is what stands in its place while the mutant is active (operands in
/// parentheses, so precedence cannot change), and <see cref="Replacement"/> is the same change as a reader would
/// write it, for the reports.
/// </summary>
internal sealed record FSharpCandidate(int Start, int End, string MutatorId, string Description, string Code, string Replacement, bool RunsOncePerProcess);

/// <summary>
/// Finds mutants in one parsed F# file by walking the untyped syntax tree. Only expressions that sit on one line are
/// mutated: the schema wraps them in <c>(if ... then ... else ...)</c> on that line, which never moves the start of
/// a line, so the offside rule sees the same layout. Some changes still do not type-check (<c>-</c> on strings);
/// the build finds those and leaves them out.
/// </summary>
internal sealed class FSharpMutantFinder
{
    private static readonly HashSet<string> s_formatFunctions = new(StringComparer.Ordinal)
    {
        "printf", "printfn", "sprintf", "eprintf", "eprintfn", "fprintf", "fprintfn", "failwithf", "kprintf", "ksprintf", "bprintf", "kbprintf", "kfprintf",
    };

    private static readonly HashSet<string> s_stringFunctions = new(StringComparer.Ordinal) { "string", "sprintf", "nameof" };

    private static readonly Dictionary<Type, PropertyInfo[]> s_children = [];

    private readonly string _text;
    private readonly int[] _lineStarts;
    private readonly Func<string, bool> _enabled;
    private readonly List<FSharpCandidate> _found = [];
    private readonly HashSet<object> _skipped = new(ReferenceEqualityComparer.Instance);

    private FSharpMutantFinder(string text, Func<string, bool> enabled)
    {
        _text = text;
        _lineStarts = LineStarts(text);
        _enabled = enabled;
    }

    /// <summary>The mutants of a parsed file, in the order they appear.</summary>
    public static List<FSharpCandidate> Find(ParsedInput tree, string text, Func<string, bool> enabled)
    {
        var finder = new FSharpMutantFinder(text, enabled);
        if (tree is ParsedInput.ImplFile file)
        {
            foreach (SynModuleOrNamespace module in file.Item.contents)
            {
                finder.Declarations(module.decls);
            }
        }

        // The same expression can be reached twice (a desugared copy); keep one of each change.
        return [.. finder._found
            .DistinctBy(c => (c.Start, c.End, c.MutatorId, c.Code))
            .OrderBy(c => c.Start).ThenByDescending(c => c.End)];
    }

    /// <summary>Offsets where each line starts.</summary>
    internal static int[] LineStarts(string text)
    {
        var starts = new List<int> { 0 };
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '\n')
            {
                starts.Add(i + 1);
            }
        }

        return [.. starts];
    }

    private void Declarations(FSharpList<SynModuleDecl> declarations)
    {
        foreach (SynModuleDecl declaration in declarations)
        {
            switch (declaration)
            {
                case SynModuleDecl.Let let:
                    foreach (SynBinding binding in let.bindings)
                    {
                        // A module value (no parameters) is computed once, when the module initializes.
                        Binding(binding, once: binding.valData.SynValInfo.CurriedArgInfos.IsEmpty);
                    }

                    break;
                case SynModuleDecl.NestedModule nested:
                    Declarations(nested.decls);
                    break;
                case SynModuleDecl.Expr expr:
                    Expression(expr.expr, once: true);
                    break;
                default:
                    Walk(declaration, once: false);
                    break;
            }
        }
    }

    private void Binding(SynBinding binding, bool once)
    {
        // inline code is copied into its callers, test assemblies included, so its mutants never run there.
        // A [<Literal>] must stay a constant.
        if (binding.isInline || binding.attributes.Any(list => list.Attributes.Any(IsLiteralAttribute)))
        {
            return;
        }

        Expression(binding.expr, once);
    }

    private static bool IsLiteralAttribute(SynAttribute attribute) =>
        LastIdent(attribute.TypeName.LongIdent) is "Literal" or "LiteralAttribute";

    private static string? LastIdent(FSharpList<Ident> idents) => idents.IsEmpty ? null : idents[idents.Length - 1].idText;

    private void Expression(SynExpr expression, bool once)
    {
        switch (expression)
        {
            case SynExpr.Quote:
            case SynExpr.InterpolatedString:
                // A quotation is data, and a hole of an interpolated string is no place for new string literals.
                return;
            case SynExpr.Lambda lambda:
                // The parser keeps the lambda as written in parsedData; the body is a desugared copy.
                Expression(lambda.parsedData is { } parsed ? parsed.Value.Item2 : lambda.body, once: false);
                return;
            case SynExpr.MatchLambda matchLambda:
                foreach (SynMatchClause clause in matchLambda.matchClauses)
                {
                    Walk(clause, once: false);
                }

                return;
            case SynExpr.Const constant:
                Constant(constant, once);
                return;
            case SynExpr.IfThenElse ifThenElse:
                Condition(ifThenElse.ifExpr, once);
                break;
            case SynExpr.ArrayOrListComputed collection:
                Collection(collection, once);
                break;
            case SynExpr.App app:
                App(app, once);
                break;
            case SynExpr.New created:
                NamedArguments(created.expr);
                break;
            case SynExpr.LetOrUse letOrUse:
                foreach (SynBinding binding in letOrUse.Item.Bindings)
                {
                    Binding(binding, once: once && binding.valData.SynValInfo.CurriedArgInfos.IsEmpty);
                }

                Expression(letOrUse.Item.Body, once);
                return;
        }

        Walk(expression, once);
    }

    /// <summary>Visits the children of any syntax node, finding the expressions inside.</summary>
    private void Walk(object node, bool once)
    {
        foreach (PropertyInfo property in Children(node.GetType()))
        {
            object? value = property.GetValue(node);
            if (value is not null)
            {
                Visit(value, once);
            }
        }
    }

    private void Visit(object value, bool once)
    {
        switch (value)
        {
            case SynExpr expression:
                Expression(expression, once);
                break;
            case SynBinding binding:
                Binding(binding, once: false);
                break;
            case SynMemberDefn.LetBindings lets:
                // static let runs once per type, a class's let once per instance.
                foreach (SynBinding binding in lets.bindings)
                {
                    Binding(binding, once: lets.isStatic && binding.valData.SynValInfo.CurriedArgInfos.IsEmpty);
                }

                break;
            case SynMemberDefn.AutoProperty property:
                Expression(property.synExpr, once: property.isStatic);
                break;
            case SynPat or SynType or SynAttributeList or SynAttribute or SynConst or SynValData or SynSimplePats or Ident or SynLongIdent or string:
                break;
            case IEnumerable sequence when IsContainer(value.GetType()):
                foreach (object? item in sequence)
                {
                    if (item is not null)
                    {
                        Visit(item, once);
                    }
                }

                break;
            default:
                Type type = value.GetType();
                if (IsTuple(type))
                {
                    foreach (PropertyInfo item in type.GetProperties().Where(p => p.Name.StartsWith("Item", StringComparison.Ordinal)))
                    {
                        if (item.GetValue(value) is { } part)
                        {
                            Visit(part, once);
                        }
                    }
                }
                else if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(FSharpOption<>))
                {
                    if (type.GetProperty("Value")!.GetValue(value) is { } inner)
                    {
                        Visit(inner, once);
                    }
                }
                else if (type.Namespace == "FSharp.Compiler.Syntax")
                {
                    Walk(value, once);
                }

                break;
        }
    }

    private static bool IsContainer(Type type) =>
        type.IsGenericType && type.GetGenericTypeDefinition() == typeof(FSharpList<>);

    private static bool IsTuple(Type type) =>
        type.IsGenericType && type.FullName?.StartsWith("System.Tuple`", StringComparison.Ordinal) == true;

    /// <summary>The fields of a union case or record that may hold syntax.</summary>
    private static PropertyInfo[] Children(Type type)
    {
        lock (s_children)
        {
            if (!s_children.TryGetValue(type, out PropertyInfo[]? properties))
            {
                // F# marks the fields of unions and records; everything else is computed from them.
                properties = [.. type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                    .Where(p => p.GetCustomAttribute<CompilationMappingAttribute>() is { SourceConstructFlags: SourceConstructFlags.Field })
                    .Where(p => !p.PropertyType.IsValueType || p.PropertyType.IsGenericType)
                    .Where(p => p.PropertyType.Namespace is not "FSharp.Compiler.SyntaxTrivia" and not "FSharp.Compiler.Text" and not "FSharp.Compiler.Xml")];
                s_children[type] = properties;
            }

            return properties;
        }
    }

    private void App(SynExpr.App app, bool once)
    {
        if (!app.isInfix && app.funcExpr is SynExpr.App { isInfix: true } inner && OperatorName(inner.funcExpr) is { } name
            && FSharpMutators.Binary.TryGetValue(name, out (string Symbol, (string Id, string To)[] Targets) binary)
            && !_skipped.Contains(app))
        {
            BinaryOperator(app, inner.argExpr, app.argExpr, inner.funcExpr.Range, binary.Targets, once);
        }
        else if (!app.isInfix && OperatorName(app.funcExpr) == "op_UnaryNegation")
        {
            Add(app.Range, "unary.remove-negate", "-x → x", "(" + Text(app.argExpr.Range) + ")", Text(app.argExpr.Range), once);
        }
        else if (!app.isInfix && app.funcExpr is SynExpr.Ident { ident.idText: "not" })
        {
            Add(app.Range, "logic.remove-not", "not x → x", "(" + Text(app.argExpr.Range) + ")", Text(app.argExpr.Range), once);
        }

        if (!app.isInfix && LastName(app.funcExpr) is { } function && s_formatFunctions.Contains(function) && app.argExpr is SynExpr.Const)
        {
            // A format string must stay a literal.
            _skipped.Add(app.argExpr);
        }

        if (app.flag == ExprAtomicFlag.Atomic)
        {
            // f(name = value) passes a named argument; xs[0] indexes. Neither is an expression to mutate.
            NamedArguments(app.argExpr);
            if (app.argExpr is SynExpr.ArrayOrListComputed)
            {
                _skipped.Add(app.argExpr);
            }
        }
    }

    private void NamedArguments(SynExpr argument)
    {
        if (argument is not SynExpr.Paren paren)
        {
            return;
        }

        IEnumerable<SynExpr> items = paren.expr is SynExpr.Tuple tuple ? tuple.exprs : [paren.expr];
        foreach (SynExpr item in items)
        {
            if (item is SynExpr.App { funcExpr: SynExpr.App { isInfix: true } inner } named && OperatorName(inner.funcExpr) == "op_Equality" && inner.argExpr is SynExpr.Ident)
            {
                _skipped.Add(named);
            }
        }
    }

    private void BinaryOperator(SynExpr.App app, SynExpr left, SynExpr right, Range operatorRange, (string Id, string To)[] targets, bool once)
    {
        if (!IsOneLine(app.Range) || !IsOneLine(operatorRange))
        {
            return;
        }

        string leftText = Text(left.Range);
        string rightText = Text(right.Range);
        string symbol = Text(operatorRange);
        foreach ((string id, string to) in targets)
        {
            // "a" + b concatenates; there is no string minus.
            if (id == "arith.plus-to-minus" && (IsStringy(left) || IsStringy(right)))
            {
                continue;
            }

            (int start, int end) = Span(app.Range);
            (int opStart, int opEnd) = Span(operatorRange);
            string replacement = string.Concat(_text.AsSpan(start, opStart - start), to, _text.AsSpan(opEnd, end - opEnd));
            Add(app.Range, id, $"{symbol} → {to}", $"({leftText}) {to} ({rightText})", replacement, once);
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
        if (condition is SynExpr.Const { constant: SynConst.Bool })
        {
            return;
        }

        string text = Text(condition.Range);
        Add(condition.Range, "conditional.negate", "if c then → if not (c) then", $"not ({text})", $"not ({text})", once);
    }

    private void Collection(SynExpr.ArrayOrListComputed collection, bool once)
    {
        if (_skipped.Contains(collection))
        {
            return;
        }

        string empty = collection.isArray ? "[||]" : "[]";
        string id = collection.isArray ? "collection.array-to-empty" : "collection.list-to-empty";
        Add(collection.Range, id, collection.isArray ? "[| a; b |] → [||]" : "[ a; b ] → []", empty, empty, once);
    }

    private void Constant(SynExpr.Const constant, bool once)
    {
        if (_skipped.Contains(constant))
        {
            return;
        }

        switch (constant.constant)
        {
            case SynConst.Bool b:
                Add(constant.Range, b.Item ? "bool.true-to-false" : "bool.false-to-true", b.Item ? "true → false" : "false → true", b.Item ? "false" : "true", b.Item ? "false" : "true", once);
                break;
            case SynConst.String s when s.synStringKind.IsRegular || s.synStringKind.IsVerbatim || s.synStringKind.IsTripleQuote:
                if (s.text.Length == 0)
                {
                    string filled = $"\"{FSharpMutators.FillText}\"";
                    Add(constant.Range, "string.empty-to-filled", $"\"\" → {filled}", filled, filled, once);
                }
                else
                {
                    Add(constant.Range, "string.to-empty", "\"text\" → \"\"", "\"\"", "\"\"", once);
                }

                break;
            default:
                if (Number(constant.constant) is ({ } zero, { } one, bool isZero))
                {
                    string to = isZero ? one : zero;
                    Add(constant.Range, isZero ? "number.zero-to-one" : "number.to-zero", $"{Text(constant.Range)} → {to}", to, to, once);
                }

                break;
        }
    }

    /// <summary>For a number literal: 0 and 1 in its type, and whether it is 0. Null for anything else.</summary>
    private static (string Zero, string One, bool IsZero)? Number(SynConst constant) => constant switch
    {
        SynConst.Int32 v => ("0", "1", v.Item == 0),
        SynConst.Int64 v => ("0L", "1L", v.Item == 0),
        SynConst.Double v => ("0.0", "1.0", v.Item == 0),
        SynConst.Single v => ("0.0f", "1.0f", v.Item == 0),
        SynConst.Decimal v => ("0M", "1M", v.Item == 0),
        SynConst.Byte v => ("0uy", "1uy", v.Item == 0),
        SynConst.SByte v => ("0y", "1y", v.Item == 0),
        SynConst.Int16 v => ("0s", "1s", v.Item == 0),
        SynConst.UInt16 v => ("0us", "1us", v.Item == 0),
        SynConst.UInt32 v => ("0u", "1u", v.Item == 0),
        SynConst.UInt64 v => ("0UL", "1UL", v.Item == 0),
        _ => null,
    };

    private void Add(Range range, string mutatorId, string description, string code, string replacement, bool once)
    {
        if (!_enabled(mutatorId) || !IsOneLine(range))
        {
            return;
        }

        (int start, int end) = Span(range);
        if (start < 0 || end > _text.Length || end <= start)
        {
            return;
        }

        _found.Add(new FSharpCandidate(start, end, mutatorId, description, code, replacement, once));
    }

    private static bool IsOneLine(Range range) => range.StartLine == range.EndLine;

    private (int Start, int End) Span(Range range) =>
        (Offset(range.StartLine, range.StartColumn), Offset(range.EndLine, range.EndColumn));

    private int Offset(int line, int column) =>
        line >= 1 && line <= _lineStarts.Length ? _lineStarts[line - 1] + column : -1;

    private string Text(Range range)
    {
        (int start, int end) = Span(range);
        return start >= 0 && end <= _text.Length && end >= start ? _text[start..end] : string.Empty;
    }

    /// <summary>The compiled name of an operator expression (<c>op_Addition</c>), or null.</summary>
    private static string? OperatorName(SynExpr expression) => LastName(expression) is { } name && name.StartsWith("op_", StringComparison.Ordinal) ? name : null;

    private static string? LastName(SynExpr expression) => expression switch
    {
        SynExpr.Ident ident => ident.ident.idText,
        SynExpr.LongIdent longIdent => LastIdent(longIdent.longDotId.LongIdent),
        _ => null,
    };
}
