using System.Collections;
using System.Reflection;
using FSharp.Compiler.Symbols;
using FSharp.Compiler.Syntax;
using Range = FSharp.Compiler.Text.Range;

namespace MutateNet.FSharp;

/// <summary>
/// Finds the mutants that keep code from filling a value of the whole process the first time it is needed, such as
/// <c>if isNull table then table &lt;- load ()</c> removed.
/// </summary>
/// <remarks>
/// A process that filled the value before shows no difference, so in a warm test host such a mutant survives or not depending on
/// what ran there earlier. The coverage pass does not see it either: the code runs as often in every run, and only the code it
/// calls runs less.
/// </remarks>
internal sealed partial class FSharpMutantFinder
{
    /// <summary>The functions that call the function they are given when there is no value yet.</summary>
    private static readonly HashSet<string> s_fallbacks = new(StringComparer.Ordinal) { "defaultWith", "orElseWith" };

    /// <summary>Code that fills a value once.</summary>
    /// <param name="Whole">All of it.</param>
    /// <param name="Deciding">The parts that say whether the value is filled.</param>
    /// <param name="Function">The body of the function it is in; null directly in a module.</param>
    private sealed record Fill(Range Whole, Range[] Deciding, Range? Function);

    private readonly List<Fill> _fills = [];

    /// <summary>Where the names of the file's <c>static let mutable</c> values stand: the checker does not say that they are static.</summary>
    private readonly HashSet<(int Line, int Column)> _staticLets = [];

    private void FindFills(ParsedInput.ImplFile file)
    {
        foreach (SynModuleOrNamespace module in file.Item.contents)
        {
            FindFills(module.decls, null);
        }
    }

    private void FindFills(object? node, Range? function)
    {
        switch (node)
        {
            case SynExpr.Quote:
                return;
            case SynExpr.Lambda lambda:
                // A function has calls of its own; whether they come first says nothing about the code around it.
                SynExpr body = Body(lambda);
                FindFills(body, body.Range);
                return;
            case SynExpr.MatchLambda matchLambda:
                FindFills(matchLambda.matchClauses, matchLambda.Range);
                return;
            case SynExpr.App { argExpr: var argument } app when LastName(Applied(app).Function) == "lock" && Unparenthesize(argument) is SynExpr.Lambda locked:
                // lock calls its function on the spot.
                FindFills(app.funcExpr, function);
                FindFills(Body(locked), function);
                return;
            case SynBinding binding when !binding.valData.SynValInfo.CurriedArgInfos.IsEmpty:
                FindFills(binding.expr, binding.expr.Range);
                return;
            case SynMemberDefn.LetBindings { isStatic: true } lets:
                foreach (SynBinding binding in lets.bindings.Where(b => b.isMutable))
                {
                    if (binding.headPat is SynPat.Named { ident.ident.idRange: var name })
                    {
                        _staticLets.Add((name.StartLine, name.StartColumn));
                    }
                }

                break;
            case SynExpr.IfThenElse ifThenElse:
                AddFill(ifThenElse, [ifThenElse.ifExpr], [ifThenElse.ifExpr.Range], [ifThenElse.thenExpr, ifThenElse.elseExpr], function);
                break;
            case SynExpr.Match match:
                AddFill(match, match.expr, match.clauses, function);
                break;
            case SynExpr.MatchBang match:
                AddFill(match, match.expr, match.clauses, function);
                break;
            case SynExpr.App app when IsFallback(app):
                // table |> Option.defaultWith (fun () -> ... table <- Some loaded ...)
                SynExpr[] parts = [.. Descendants(app, intoFunctions: false).OfType<SynExpr>()];
                AddFill(app, [.. parts.Where(p => p is SynExpr.Ident or SynExpr.LongIdent)], [], [.. parts.OfType<SynExpr.Lambda>().Select(Body)], function);
                break;
        }

        foreach (object child in ChildNodes(node))
        {
            FindFills(child, function);
        }
    }

    private void AddFill(SynExpr match, SynExpr matched, IEnumerable<SynMatchClause> clauses, Range? function)
    {
        SynMatchClause[] arms = [.. clauses];
        SynExpr[] guards = [.. arms.Select(a => a.whenExpr?.Value).OfType<SynExpr>()];
        AddFill(match, [matched, .. guards], [matched.Range, .. arms.Select(a => a.pat.Range), .. guards.Select(g => g.Range)], arms.Select(a => a.resultExpr), function);
    }

    private void AddFill(SynExpr whole, IEnumerable<object?> deciding, Range[] ranges, IEnumerable<object?> rest, Range? function)
    {
        HashSet<string> read = [.. deciding.SelectMany(d => Descendants(d, intoFunctions: true).Prepend(d)).SelectMany(ProcessState)];
        if (read.Count > 0 && rest.SelectMany(r => Descendants(r, intoFunctions: true).Prepend(r)).Any(n => Assigned(n) is { } filled && read.Contains(filled)))
        {
            _fills.Add(new Fill(whole.Range, ranges, function));
        }
    }

    /// <summary>
    /// True when a change from <paramref name="start"/> to <paramref name="end"/> holds such code, or is part of what decides
    /// whether the value is filled. The code that fills it is not meant: it runs once, which the coverage pass does see.
    /// </summary>
    private bool IsKeptFromFilling(int start, int end) => _fills.Any(fill =>
        Within(Span(fill.Whole), (start, end)) && (fill.Function is not { } function || Within((start, end), Span(function)))
        || fill.Deciding.Any(d => Within((start, end), Span(d))));

    private static bool Within((int Start, int End) inner, (int Start, int End) outer) => outer.Start <= inner.Start && inner.End <= outer.End;

    private static bool IsFallback(SynExpr.App app)
    {
        bool piped = app.funcExpr is SynExpr.App { isInfix: true } inner && OperatorName(inner.funcExpr) == "op_PipeRight";
        return LastName(Applied(piped ? app.argExpr : app).Function) is { } name && s_fallbacks.Contains(name);
    }

    /// <summary>The body as written; <c>body</c> itself is a desugared copy.</summary>
    private static SynExpr Body(SynExpr.Lambda lambda) => lambda.parsedData is { } parsed ? parsed.Value.Item2 : lambda.body;

    /// <summary>The value an assignment fills (<c>x &lt;- v</c>, <c>cell.Value &lt;- v</c> or <c>cell := v</c>), when it lives as long as the process.</summary>
    private string? Assigned(object? node) => node switch
    {
        SynExpr.LongIdentSet set => Target([.. set.longDotId.LongIdent]),
        SynExpr.App { funcExpr: SynExpr.App { isInfix: true } inner } when OperatorName(inner.funcExpr) == "op_ColonEquals" => ProcessState(Unparenthesize(inner.argExpr)).LastOrDefault(),
        _ => null,
    };

    private string? Target(Ident[] names)
    {
        if (ProcessState(names[^1]) is { } state)
        {
            return state;
        }

        return names is [.., var cell, { idText: "Value" }] ? ProcessState(cell) : null;
    }

    private IEnumerable<string> ProcessState(object? expression) => expression switch
    {
        SynExpr.Ident ident => new[] { ProcessState(ident.ident) }.OfType<string>(),
        SynExpr.LongIdent longIdent => longIdent.longDotId.LongIdent.Select(ProcessState).OfType<string>(),
        _ => [],
    };

    /// <summary>What a name stands for, when it is a mutable value, a reference cell or a property that all code in the process shares.</summary>
    private string? ProcessState(Ident name)
    {
        if (_symbols.Function(name.idRange)?.Member is not { } member)
        {
            return null;
        }

        if (member.IsProperty || member.IsPropertyGetterMethod || member.IsPropertySetterMethod)
        {
            return member.IsInstanceMember ? null : $"{member.DeclaringEntity?.Value.DisplayName}.{member.DisplayName}";
        }

        // Values of a referenced assembly have no place in the source, and the member's own property throws for them.
        if (((FSharpSymbol)member).DeclarationLocation?.Value is not { } declared)
        {
            return null;
        }

        bool shared = member.IsModuleValueOrMember && member.CurriedParameterGroups.Count == 0;
        bool isStatic = shared || _staticLets.Contains((declared.StartLine, declared.StartColumn));
        return isStatic && (member.IsMutable || FSharpTypes.Name(FSharpTypes.Strip(member.FullType)) == "Microsoft.FSharp.Core.FSharpRef")
            ? $"{declared.FileName}:{declared.StartLine}:{declared.StartColumn}"
            : null;
    }

    /// <summary>All syntax below a node, without the insides of functions unless <paramref name="intoFunctions"/>.</summary>
    private static IEnumerable<object> Descendants(object? node, bool intoFunctions)
    {
        foreach (object child in ChildNodes(node))
        {
            yield return child;
            if (intoFunctions || child is not (SynExpr.Lambda or SynExpr.MatchLambda))
            {
                foreach (object descendant in Descendants(child, intoFunctions))
                {
                    yield return descendant;
                }
            }
        }
    }

    /// <summary>The syntax directly below a node; lists, options and tuples are looked through.</summary>
    private static IEnumerable<object> ChildNodes(object? node)
    {
        switch (node)
        {
            case null or SynPat or SynType or SynAttributeList or SynAttribute or SynConst or SynValData or SynSimplePats or Ident or SynLongIdent or string:
                return [];
            case SynExpr.Lambda lambda:
                return [Body(lambda)];
            case IEnumerable list:
                return list.Cast<object?>().OfType<object>();
            default:
                Type type = node.GetType();
                PropertyInfo[] properties = IsTuple(type) ? type.GetProperties() : s_children.GetValue(type, Children);
                return properties.Select(p => p.GetValue(node)).OfType<object>();
        }
    }
}
