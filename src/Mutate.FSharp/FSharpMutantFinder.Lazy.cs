using System.Collections;
using System.Reflection;
using FSharp.Compiler.Symbols;
using FSharp.Compiler.Syntax;
using Microsoft.FSharp.Collections;
using Range = FSharp.Compiler.Text.Range;

namespace MutateNet.FSharp;

/// <summary>
/// Finds the mutants that keep code from filling a value of the whole process the first time it is needed, such as
/// <c>if isNull table then table &lt;- load ()</c> removed, or a <c>match cache.TryGetValue key with</c> that adds what is missing.
/// </summary>
/// <remarks>
/// A process that filled the value, or added that entry, before shows no difference, so in a warm test host such a mutant survives or not depending on
/// what ran there earlier. The coverage pass does not see it either: the code runs as often in every run, and only the code it
/// calls runs less.
/// </remarks>
internal sealed partial class FSharpMutantFinder
{
    /// <summary>The functions that call the function they are given when there is no value yet.</summary>
    private static readonly HashSet<string> s_fallbacks = new(StringComparer.Ordinal) { "defaultWith", "orElseWith" };

    /// <summary>The methods that put something into the collection they are called on.</summary>
    private static readonly HashSet<string> s_adding = new(StringComparer.Ordinal)
    {
        "Add", "TryAdd", "AddRange", "AddOrUpdate", "AddFirst", "AddLast", "Insert", "Push", "Enqueue", "Set", "UnionWith",
    };

    /// <summary>The methods that fill what is missing by themselves.</summary>
    private static readonly HashSet<string> s_filling = new(StringComparer.Ordinal) { "GetOrAdd", "GetOrCreate", "GetOrCreateAsync", "GetOrCreateValue" };

    /// <summary>Code that fills a value once.</summary>
    /// <param name="Whole">All of it.</param>
    /// <param name="Deciding">The parts that say whether the value is filled.</param>
    /// <param name="Function">The body of the function it is in; null directly in a module.</param>
    private sealed record Fill(Range Whole, Range[] Deciding, Range? Function);

    private readonly List<Fill> _fills = [];

    /// <summary>
    /// Where the names of values stand that live on though the checker calls them local: <c>static let</c>, and what a function
    /// that is returned keeps (<c>let cache = Dictionary() in fun key -> ...</c>).
    /// </summary>
    private readonly HashSet<(int Line, int Column)> _kept = new();

    /// <summary>The local names whose value was read from shared state, by where they stand.</summary>
    private readonly Dictionary<(int Line, int Column), (HashSet<string> State, Range Value)> _readBefore = [];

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
                Keep(lets.bindings);
                break;
            case SynExpr.LetOrUse letOrUse:
                if (ReturnsFunction(letOrUse))
                {
                    Keep(letOrUse.Item.Bindings);
                }

                RememberReads(letOrUse.Item.Bindings);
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
            case SynExpr.App { isInfix: false } app when Method(app) is { } method && s_filling.Contains(method.Name) && method.Collection is not null:
                // cache.GetOrAdd(key, load): the key decides, the function given runs once.
                _fills.Add(new Fill(app.Range, [.. Arguments(app.argExpr).Where(a => Unparenthesize(a) is not SynExpr.Lambda).Select(a => a.Range)], function));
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
        object?[] conditions = [.. deciding.SelectMany(d => Whole(d, intoFunctions: true))];
        HashSet<string> read = [.. conditions.SelectMany(SharedState)];
        var values = new List<Range>(ranges);
        foreach ((HashSet<string> state, Range value) in conditions.OfType<SynExpr>().Select(ReadBefore).OfType<(HashSet<string>, Range)>())
        {
            read.UnionWith(state);
            values.Add(value);
        }

        // if seen.Add item then: asks and fills
        if (conditions.Any(c => Filled(c) is not null) || read.Overlaps(rest.SelectMany(r => Whole(r, intoFunctions: true)).Select(Filled).OfType<string>()))
        {
            _fills.Add(new Fill(whole.Range, [.. values], function));
        }
    }

    private void Keep(IEnumerable<SynBinding> bindings) => _kept.UnionWith(Names(bindings).Select(n => Place(n.Name)));

    /// <summary><c>let found, value = cache.TryGetValue key</c>: a check of <c>found</c> is one of the cache.</summary>
    private void RememberReads(IEnumerable<SynBinding> bindings)
    {
        foreach ((Ident name, SynExpr value) in Names(bindings))
        {
            HashSet<string> state = [.. Whole(value, intoFunctions: false).SelectMany(SharedState)];
            if (state.Count > 0 && Unparenthesize(value) is not (SynExpr.Lambda or SynExpr.MatchLambda))
            {
                _readBefore[Place(name)] = (state, value.Range);
            }
        }
    }

    private (HashSet<string>, Range)? ReadBefore(SynExpr expression)
    {
        Ident? name = expression switch
        {
            SynExpr.Ident ident => ident.ident,
            SynExpr.LongIdent { longDotId: var names } => names.LongIdent[0],
            _ => null,
        };
        return name is { } used && Declared(used) is { } declared && _readBefore.TryGetValue(declared, out var before)
            ? before
            : null;
    }

    /// <summary>Where a local name is declared.</summary>
    private (int Line, int Column)? Declared(Ident name) =>
        // The member's own DeclarationLocation throws for what other assemblies declare; the symbol's is null there.
        _symbols.Function(name.idRange)?.Member is { IsModuleValueOrMember: false } member && ((FSharpSymbol)member).DeclarationLocation is { Value: var declared }
            ? (declared.StartLine, declared.StartColumn)
            : null;

    private static (int Line, int Column) Place(Ident name) => (name.idRange.StartLine, name.idRange.StartColumn);

    /// <summary>The names that bindings without parameters give, with the value each is taken from.</summary>
    private static IEnumerable<(Ident Name, SynExpr Value)> Names(IEnumerable<SynBinding> bindings) =>
        bindings.Where(b => b.valData.SynValInfo.CurriedArgInfos.IsEmpty).SelectMany(b => Names(b.headPat).Select(n => (n, b.expr)));

    private static IEnumerable<Ident> Names(SynPat pattern) => pattern switch
    {
        SynPat.Named named => [named.ident.ident],
        SynPat.Paren paren => Names(paren.pat),
        SynPat.Typed typed => Names(typed.pat),
        SynPat.Tuple tuple => tuple.elementPats.SelectMany(Names),
        _ => [],
    };

    private static bool ReturnsFunction(SynExpr expression) => expression switch
    {
        SynExpr.LetOrUse letOrUse => ReturnsFunction(letOrUse.Item.Body),
        SynExpr.Sequential sequential => ReturnsFunction(sequential.expr2),
        SynExpr.Paren paren => ReturnsFunction(paren.expr),
        SynExpr.Lambda or SynExpr.MatchLambda => true,
        _ => false,
    };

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

    /// <summary>
    /// The shared state that code fills: a value it assigns (<c>x &lt;- v</c>, <c>cell.Value &lt;- v</c>, <c>cell := v</c>), or a
    /// collection it puts something in (<c>cache[key] &lt;- v</c>, <c>cache.Add(key, v)</c>).
    /// </summary>
    private string? Filled(object? node) => node switch
    {
        SynExpr.LongIdentSet { longDotId: var target } => target.LongIdent.ToArray() switch
        {
            [.., var cell, { idText: "Value" }] when SharedState(cell) is { } state => state,
            var names => SharedState(names[^1]),
        },
        SynExpr.App { funcExpr: SynExpr.App { isInfix: true } inner } when OperatorName(inner.funcExpr) == "op_ColonEquals" => Collection(inner.argExpr),
        SynExpr.App { isInfix: false } app when Method(app) is { } method && (s_adding.Contains(method.Name) || s_filling.Contains(method.Name)) => method.Collection,
        SynExpr.DotIndexedSet set => Collection(set.objectExpr),
        SynExpr.Set { targetExpr: SynExpr.App entry } => Collection(entry.funcExpr),
        SynExpr.NamedIndexedPropertySet set => State(set.longDotId.LongIdent),
        _ => null,
    };

    /// <summary>The method in <c>cache.Add(key, value)</c>, and the shared state it is called on.</summary>
    private (string Name, string? Collection)? Method(SynExpr.App app)
    {
        SynExpr function = app.funcExpr is SynExpr.TypeApp typed ? typed.expr : app.funcExpr;
        return function switch
        {
            SynExpr.LongIdent { longDotId: var names } => (LastIdent(names.LongIdent).idText, State(names.LongIdent.SkipLast(1))),
            SynExpr.DotGet get => (LastIdent(get.longDotId.LongIdent).idText, Collection(get.expr)),
            _ => null,
        };
    }

    private string? Collection(SynExpr expression) => State(IdentsOf(Unparenthesize(expression)));

    private IEnumerable<string> SharedState(object? expression) => IdentsOf(expression).Select(SharedState).OfType<string>();

    /// <summary>The shared state in <c>Module.cache.Entries</c>: only one of the names can be it, since what follows belongs to it.</summary>
    private string? State(IEnumerable<Ident> names) => names.Select(SharedState).OfType<string>().ToArray() is [.., var state] ? state : null;

    private static FSharpList<Ident> IdentsOf(object? expression) => expression switch
    {
        SynExpr.Ident ident => [ident.ident],
        SynExpr.LongIdent longIdent => longIdent.longDotId.LongIdent,
        _ => [],
    };

    /// <summary>What a name stands for, when it is a value or property that all code in the process shares.</summary>
    private string? SharedState(Ident name)
    {
        if (_symbols.Function(name.idRange)?.Member is not { } member)
        {
            return null;
        }

        if (member.IsProperty || member.IsPropertyGetterMethod || member.IsPropertySetterMethod)
        {
            return member.IsInstanceMember ? null : $"{member.DeclaringEntity?.Value.DisplayName}.{member.DisplayName}";
        }

        if (member.IsModuleValueOrMember)
        {
            return member.CurriedParameterGroups.Count == 0 ? member.FullName : null;
        }

        return Declared(name) is { } declared && _kept.Contains(declared) ? $"{declared.Line}:{declared.Column}" : null;
    }

    /// <summary>A node and all syntax below it.</summary>
    private static IEnumerable<object?> Whole(object? node, bool intoFunctions) => [node, .. Descendants(node, intoFunctions)];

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
