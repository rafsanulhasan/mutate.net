using FSharp.Compiler.Symbols;
using FSharp.Compiler.Syntax;
using Microsoft.FSharp.Collections;
using Range = FSharp.Compiler.Text.Range;

namespace MutateNet.FSharp;

/// <summary>Function bodies, statements and match arms.</summary>
internal sealed partial class FSharpMutantFinder
{
    private static readonly HashSet<string> s_throwing = new(StringComparer.Ordinal) { "raise", "failwith", "failwithf", "invalidArg", "invalidOp", "nullArg", "rethrow" };

    /// <summary>Computation expressions whose result a <c>return</c> gives, so that their body can be replaced by one.</summary>
    private static readonly HashSet<string> s_returning = new(StringComparer.Ordinal) { "task", "async", "backgroundTask" };

    private static readonly HashSet<string> s_collections = new(StringComparer.Ordinal) { "list", "array", "seq" };

    /// <summary>
    /// The mutants of a whole function body: the block emptied, and the returned values. Returns what the function
    /// returns, when the type checker knows.
    /// </summary>
    private FSharpType? FunctionBody(SynBinding binding, bool once)
    {
        int arguments = binding.valData.SynValInfo.CurriedArgInfos.Length;
        Range? name = binding.headPat switch
        {
            SynPat.LongIdent pattern => LastIdent(pattern.longDotId.LongIdent)?.idRange,
            SynPat.Named pattern => pattern.ident.ident.idRange,
            _ => null,
        };
        if (arguments == 0 || name is null)
        {
            return null;
        }

        FSharpType? returned = _symbols.Definition(name.Value)?.ReturnType(arguments);
        SynExpr body = binding.expr;
        while (body is SynExpr.Typed typed)
        {
            body = typed.expr; // let f x : int = ... keeps the type on the outside
        }

        if (returned is not null)
        {
            ReturnedValue(body, returned, once);
        }

        if (IsSeveralStatements(body))
        {
            Add(body.Range, "block.remove", FSharpTypes.IsUnit(returned) ? "()" : FSharpMutators.Default, null, once);
        }
        else if (body is SynExpr.App { argExpr: SynExpr.ComputationExpr computation } app && LastName(app.funcExpr) is { } builder && IsSeveralStatements(computation.expr))
        {
            if (s_returning.Contains(builder))
            {
                StatementSwitch(computation.expr.Range, "block.remove", $"return {FSharpMutators.Default}", builder, once);
            }
            else if (builder == "seq" && Text(computation.expr.Range).Contains("yield", StringComparison.Ordinal))
            {
                StatementSwitch(computation.expr.Range, "block.remove", "()", builder, once);
            }
        }

        return returned;
    }

    private static bool IsSeveralStatements(SynExpr body) => body is SynExpr.Sequential or SynExpr.LetOrUse;

    /// <summary>The body of an if, a loop or a finally: emptied when it has several statements (one is a statement mutant).</summary>
    private void InnerBlock(SynExpr body, bool once)
    {
        if (!IsSeveralStatements(body) || (_computation is { } kind && s_collections.Contains(kind) && !Text(body.Range).Contains("yield", StringComparison.Ordinal)))
        {
            return;
        }

        StatementSwitch(body.Range, "block.remove", "()", once);
    }

    /// <summary>
    /// A mutant of a statement. In a computation expression the switch goes without parentheses, since <c>do!</c>, <c>yield</c>
    /// and <c>return</c> may not stand in them, and only where it cannot take in what follows on the line.
    /// </summary>
    private void StatementSwitch(Range range, string id, string code, bool once) => StatementSwitch(range, id, code, _computation, once);

    private void StatementSwitch(Range range, string id, string code, string? computation, bool once)
    {
        if (computation is null)
        {
            Add(range, id, code, null, once);
        }
        else if ((s_returning.Contains(computation) || s_collections.Contains(computation)) && EndsLine(range))
        {
            // Other builders may have no Zero, or read a call as an operation of their own.
            Add(range, id, code, null, once, FSharpPlacement.Statement);
        }
    }

    /// <summary>True when nothing but a comment or closing brackets follows on the last line of the range.</summary>
    private bool EndsLine(Range range)
    {
        int at = Offset(range.EndLine, range.EndColumn);
        while (at < _text.Length && _text[at] is not ('\r' or '\n'))
        {
            if (_text[at] == '/' && at + 1 < _text.Length && _text[at + 1] == '/')
            {
                return true;
            }

            if (_text[at] is not (' ' or ')' or '}' or ']'))
            {
                return false;
            }

            at++;
        }

        return true;
    }

    /// <summary>An expression where a statement stands: a call, an assignment, a <c>do!</c>, a <c>yield</c> or a throw goes away.</summary>
    private void Statement(SynExpr expression, bool once)
    {
        switch (expression)
        {
            case SynExpr.YieldOrReturn or SynExpr.YieldOrReturnFrom:
                if (Text(expression.Range).StartsWith("yield", StringComparison.Ordinal) && _computation is not null)
                {
                    StatementSwitch(expression.Range, "statement.remove-yield-return", "()", once);
                }

                return;
            case SynExpr.DoBang:
                StatementSwitch(expression.Range, "statement.remove-expression", "()", once);
                return;
            case SynExpr.LongIdentSet or SynExpr.DotSet or SynExpr.Set or SynExpr.DotIndexedSet or SynExpr.NamedIndexedPropertySet or SynExpr.DotNamedIndexedPropertySet:
                StatementSwitch(expression.Range, "statement.remove-expression", "()", once);
                return;
            case SynExpr.App { isInfix: false } app:
                if (_computation is { } kind && !s_returning.Contains(kind))
                {
                    return; // [ f x ] yields the value of f x
                }

                if (IsThrow(app))
                {
                    StatementSwitch(app.Range, "statement.remove-throw", "()", once);
                }
                else if (IsIgnored(app))
                {
                    StatementSwitch(app.Range, "statement.remove-expression", "()", once);
                }
                else if (app.funcExpr is not SynExpr.App { isInfix: true } inner || OperatorName(inner.funcExpr) == "op_PipeRight")
                {
                    StatementSwitch(app.Range, "statement.remove-void-call", "()", once);
                }

                return;
        }
    }

    private static bool IsThrow(SynExpr expression)
    {
        while (expression is SynExpr.App { isInfix: false } app)
        {
            expression = app.funcExpr;
        }

        return expression is SynExpr.Ident { ident.idText: var name } && s_throwing.Contains(name);
    }

    /// <summary><c>x |> ignore</c> or <c>ignore x</c>.</summary>
    private static bool IsIgnored(SynExpr.App app) =>
        LastName(app.funcExpr) == "ignore"
        || (app.funcExpr is SynExpr.App { isInfix: true } inner && OperatorName(inner.funcExpr) == "op_PipeRight" && LastName(app.argExpr) == "ignore");

    /// <summary>The arms of a match: each one but <c>_</c> switched off, and the patterns that combine others.</summary>
    private void Clauses(SynExpr match, FSharpList<SynMatchClause> clauses, bool once, bool unit)
    {
        foreach (SynMatchClause clause in clauses)
        {
            CombinedPatterns(match, clause.pat, once);
            if (clauses.Length > 1 && !(clause.pat is SynPat.Wild && clause.whenExpr is null))
            {
                RemoveArm(clause, once);
            }

            if (clause.whenExpr is { } guard)
            {
                InPlainCode(() => Expression(guard.Value, once));
            }

            Expression(clause.resultExpr, once, unit);
        }
    }

    private void RemoveArm(SynMatchClause clause, bool once)
    {
        const string id = "switch.remove-arm";
        if (!_enabled(id))
        {
            return;
        }

        (int Start, int End) shown = Span(clause.Range);
        if (clause.whenExpr is { } guard)
        {
            if (IsBlock(guard.Value.Range))
            {
                (int start, int end) = Span(guard.Value.Range);
                _found.Add(new FSharpCandidate(start, end, id, FSharpMutators.Describe(id), "false", "", once) { Shown = shown });
            }

            return;
        }

        int at = Span(clause.pat.Range).End;
        _found.Add(new FSharpCandidate(at, at, id, FSharpMutators.Describe(id), "", "", once) { Placement = FSharpPlacement.Guard, Shown = shown });
    }

    /// <summary>
    /// <c>P | Q</c> ↔ <c>P &amp; Q</c> inside a pattern. A pattern cannot be switched, so the whole match is. Two
    /// constants or two cases never match together, which <c>switch.remove-arm</c> covers.
    /// </summary>
    private void CombinedPatterns(SynExpr match, SynPat pattern, bool once)
    {
        switch (pattern)
        {
            case SynPat.Paren paren:
                CombinedPatterns(match, paren.pat, once);
                break;
            case SynPat.Typed typed:
                CombinedPatterns(match, typed.pat, once);
                break;
            case SynPat.Or or:
                CombinedPatterns(match, or.lhsPat, once);
                CombinedPatterns(match, or.rhsPat, once);
                if (CanMatchTogether(or.lhsPat) || CanMatchTogether(or.rhsPat))
                {
                    MatchSwitch(match, or.trivia.BarRange, "pattern.or-to-and", "&", once);
                }

                break;
            case SynPat.Ands { pats: var both } when both.Length == 2 && !both.Any(BindsNames):
                int from = Span(both[0].Range).End, at = _text.IndexOf('&', from);
                if (at >= 0 && at < Span(both[1].Range).Start)
                {
                    (int start, int end) = Span(match.Range);
                    MatchSwitch(match, string.Concat(Text(start, at), "|", Text(at + 1, end)), "pattern.and-to-or", once);
                }

                break;
        }
    }

    private void MatchSwitch(SynExpr match, Range token, string id, string to, bool once) => MatchSwitch(match, Edited(match.Range, token, to), id, once);

    private void MatchSwitch(SynExpr match, string code, string id, bool once)
    {
        if (_computation is null)
        {
            Add(match.Range, id, code, null, once);
        }
        else if (EndsLine(match.Range))
        {
            Add(match.Range, id, code, null, once, FSharpPlacement.Statement);
        }
    }

    private static bool CanMatchTogether(SynPat pattern) => pattern switch
    {
        SynPat.Paren paren => CanMatchTogether(paren.pat),
        SynPat.IsInst or SynPat.Tuple or SynPat.Record => true,
        _ => false,
    };

    private static bool BindsNames(SynPat pattern) => pattern switch
    {
        SynPat.Named or SynPat.As => true,
        SynPat.Paren paren => BindsNames(paren.pat),
        SynPat.LongIdent { argPats: SynArgPats.Pats arguments } => arguments.pats.Any(BindsNames),
        SynPat.LongIdent { argPats: SynArgPats.NamePatPairs } => true,
        SynPat.Tuple tuple => tuple.elementPats.Any(BindsNames),
        SynPat.Record => true,
        _ => false,
    };

    /// <summary>
    /// The values a function can end with (each branch's last expression), replaced by the plainest value of the
    /// returned type (strong profile).
    /// </summary>
    private void ReturnedValue(SynExpr value, FSharpType type, bool once)
    {
        switch (value)
        {
            case SynExpr.Paren paren:
                ReturnedValue(paren.expr, type, once);
                return;
            case SynExpr.Sequential sequential:
                ReturnedValue(sequential.expr2, type, once);
                return;
            case SynExpr.LetOrUse letOrUse:
                ReturnedValue(letOrUse.Item.Body, type, once);
                return;
            case SynExpr.IfThenElse { elseExpr: { } other } ifThenElse:
                ReturnedValue(ifThenElse.thenExpr, type, once);
                ReturnedValue(other.Value, type, once);
                return;
            case SynExpr.Match match:
                foreach (SynMatchClause clause in match.clauses)
                {
                    ReturnedValue(clause.resultExpr, type, once);
                }

                return;
            case SynExpr.TryWith tryWith:
                ReturnedValue(tryWith.tryExpr, type, once);
                foreach (SynMatchClause clause in tryWith.withCases)
                {
                    ReturnedValue(clause.resultExpr, type, once);
                }

                return;
            case SynExpr.TryFinally tryFinally:
                ReturnedValue(tryFinally.tryExpr, type, once);
                return;
            case SynExpr.App { argExpr: SynExpr.ComputationExpr computation } app when LastName(app.funcExpr) is { } builder && s_returning.Contains(builder):
                if (type is { HasTypeDefinition: true } && type.GenericArguments is [var result])
                {
                    ComputedValue(computation.expr, FSharpTypes.Strip(result), once);
                }

                return;
            case SynExpr.IfThenElse or SynExpr.Lambda or SynExpr.MatchLambda or SynExpr.Const or SynExpr.Null or SynExpr.InterpolatedString
                or SynExpr.ArrayOrList or SynExpr.ArrayOrListComputed or SynExpr.AddressOf:
                return; // a function, or a literal, which has its own mutants
        }

        if (IsThrow(value) || LastName(value) is "None" or "ValueNone" or "empty" or "Empty" || PlainValue(type) is not ({ } id, { } code) || Text(value.Range) == code)
        {
            return;
        }

        Add(value.Range, id, code, null, once);
    }

    /// <summary>The <c>return</c>s of a task or async body.</summary>
    private void ComputedValue(SynExpr body, FSharpType type, bool once)
    {
        switch (body)
        {
            case SynExpr.Sequential sequential:
                ComputedValue(sequential.expr2, type, once);
                break;
            case SynExpr.LetOrUse letOrUse:
                ComputedValue(letOrUse.Item.Body, type, once);
                break;
            case SynExpr.IfThenElse { elseExpr: { } other } ifThenElse:
                ComputedValue(ifThenElse.thenExpr, type, once);
                ComputedValue(other.Value, type, once);
                break;
            case SynExpr.Match match:
                foreach (SynMatchClause clause in match.clauses)
                {
                    ComputedValue(clause.resultExpr, type, once);
                }

                break;
            case SynExpr.YieldOrReturn result when Text(result.Range).StartsWith("return", StringComparison.Ordinal):
                ReturnedValue(result.expr, type, once);
                break;
        }
    }

    private static (string Id, string Code)? PlainValue(FSharpType type)
    {
        const string collection = "return.empty-collection";
        if (type.IsGenericParameter || type.IsStructTupleType)
        {
            return ("return.default", FSharpMutators.Default);
        }

        if (type is not { HasTypeDefinition: true } || type.TypeDefinition.IsByRef)
        {
            return null;
        }

        if (type.TypeDefinition.IsArrayType)
        {
            return type.TypeDefinition.ArrayRank == 1 ? (collection, "[||]") : null;
        }

        return FSharpTypes.Name(type) switch
        {
            "System.String" => ("return.empty-string", "\"\""),
            "Microsoft.FSharp.Collections.FSharpList" or "Microsoft.FSharp.Collections.List" => (collection, "[]"),
            "Microsoft.FSharp.Collections.FSharpSet" or "Microsoft.FSharp.Collections.Set" => (collection, "Set.empty"),
            "Microsoft.FSharp.Collections.FSharpMap" or "Microsoft.FSharp.Collections.Map" => (collection, "Map.empty"),
            "System.Collections.Generic.IEnumerable" => (collection, "Seq.empty"),
            "System.Collections.Generic.IReadOnlyList" or "System.Collections.Generic.IReadOnlyCollection"
                or "System.Collections.Generic.ICollection" or "System.Collections.Generic.IList" => (collection, $"([||] :> {FSharpTypes.Name(type)}<_>)"),
            "System.Collections.Generic.List" or "System.Collections.Generic.HashSet" or "System.Collections.Generic.Queue"
                or "System.Collections.Generic.Stack" => (collection, $"{FSharpTypes.Name(type)}<_>()"),
            "System.Collections.Generic.Dictionary" => (collection, "System.Collections.Generic.Dictionary<_, _>()"),
            "Microsoft.FSharp.Core.FSharpOption" or "Microsoft.FSharp.Core.Option" => ("return.default", "None"),
            "Microsoft.FSharp.Core.FSharpValueOption" or "Microsoft.FSharp.Core.ValueOption" => ("return.default", "ValueNone"),
            "System.Boolean" => ("return.default", "false"),
            _ when type.TypeDefinition.IsValueType => ("return.default", FSharpMutators.Default),
            _ => null,
        };
    }
}
