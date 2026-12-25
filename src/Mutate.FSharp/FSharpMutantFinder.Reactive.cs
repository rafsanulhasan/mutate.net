using FSharp.Compiler.Symbols;
using FSharp.Compiler.Syntax;
using MutateNet.Core;

namespace MutateNet.FSharp;

/// <summary>
/// Methods of System.Reactive: <c>source.Where(fun x -> x > 0)</c>. The functions of FSharp.Control.Reactive are swapped by
/// name (<see cref="FSharpSwaps.Functions"/>). The operators come from the table C# uses too.
/// </summary>
internal sealed partial class FSharpMutantFinder
{
    private const string RxOperators = "System.Reactive.Linq.Observable.";

    private static readonly ILookup<string, (string To, string Id)> s_rxSwaps =
        ReactiveOperators.Swaps.SelectMany(s => s.Names, (s, n) => (n.From, n.To, s.Descriptor.Id)).ToLookup(s => s.From, s => (s.To, s.Id), StringComparer.Ordinal);

    private static readonly Dictionary<string, string> s_rxRemovals =
        ReactiveOperators.Removals.SelectMany(r => r.Names, (r, name) => (name, r.Descriptor.Id)).ToDictionary(r => r.name, r => r.Id, StringComparer.Ordinal);

    private void Reactive(SynExpr.App app, Ident called, FSharpFunctionUse use, IReadOnlyList<SynExpr> arguments, bool once)
    {
        string name = called.idText;
        string text = Text(app.Range);
        string source = text[..(Span(called.idRange).Start - Span(app.Range).Start)].TrimEnd();
        if (source is not [.. { Length: > 0 }, '.'])
        {
            return;
        }

        source = source[..^1].TrimEnd();
        switch (name)
        {
            case "Subscribe":
                foreach ((int index, string id) in use.Parameters.Select((p, i) => (i, p.Name?.Value)).Where(p => p.Value is "onError" or "onCompleted")
                    .Select(p => (p.i, p.Value == "onError" ? ReactiveOperators.DropErrorHandler.Id : ReactiveOperators.DropCompletedHandler.Id)))
                {
                    if (arguments.Count == use.Parameters.Count && arguments.All(a => NamedArgument(a) is null) && IsReactive(use))
                    {
                        Add(app.Range, id, WithArguments(app, app.argExpr, arguments.Where((_, i) => i != index)), null, once);
                    }
                }

                return;

            case "OnError" when arguments.Count == 1 && (IsReactive(use) || use.FullName.StartsWith("System.IObserver", StringComparison.Ordinal)):
                Add(app.Range, ReactiveOperators.ErrorToCompleted.Id, source + ".OnCompleted()", null, once);
                return;

            case "DisposeWith" when IsReactive(use):
                Add(app.Range, ReactiveOperators.LeakSubscription.Id, source, null, once);
                return;
        }

        if (!use.FullName.StartsWith(RxOperators, StringComparison.Ordinal))
        {
            return;
        }

        bool isStatic = IsObservableClass(source);
        if (name == "RefCount" && arguments.Count == 0 && ReceiverCall(app) is ("Publish" or "Replay", { } shared) && !IsObservableClass(shared))
        {
            Add(app.Range, ReactiveOperators.RemoveShare.Id, shared + ".AsObservable()", null, once);
        }

        if (name == "SelectMany" && arguments.Count == 1 && !isStatic && ReturnsStream(use.Parameters[^1].Type))
        {
            Add(app.Range, ReactiveOperators.Flatten.Id, Edited(app.Range, called.idRange, "Select") + ".Switch()", null, once);
        }

        foreach ((string to, string id) in s_rxSwaps[name])
        {
            if (Fits(use, name, to, arguments, isStatic))
            {
                Add(app.Range, id, name == "Replay" ? source + ".Publish()" : Edited(app.Range, called.idRange, to), null, once);
            }
        }

        if (!isStatic && s_rxRemovals.TryGetValue(name, out string? removal))
        {
            Add(app.Range, removal, source + ".AsObservable()", null, once);
        }
    }

    /// <summary>True for the class in <c>Observable.Merge(a, b)</c>, where a stream stands in <c>a.Merge(b)</c>.</summary>
    private static bool IsObservableClass(string source) => source == "Observable" || source.EndsWith(".Observable", StringComparison.Ordinal);

    /// <summary>False for the swaps that this overload's twin does not have.</summary>
    private static bool Fits(FSharpFunctionUse use, string from, string to, IReadOnlyList<SynExpr> arguments, bool isStatic)
    {
        string[] types = [.. use.Parameters.Select(p => FSharpTypes.Name(FSharpTypes.Strip(p.Type)) ?? "")];
        return (from, to) switch
        {
            ("Merge", "Switch") => arguments.Count == 0 && !isStatic,
            ("Merge", "Concat") => !types.Any(t => t is "System.Int32" or "System.Reactive.Concurrency.IScheduler"),
            ("Any", "All") => arguments.Count == 1,
            ("TakeUntil", "SkipUntil") => types.Any(t => t is "System.IObservable" or "System.DateTimeOffset"),
            ("Throttle", "Sample") or ("Sample", "Throttle") => types.Contains("System.TimeSpan"),
            ("Replay", "Publish") => !types.Contains("System.Func"),
            ("Zip", "CombineLatest") => !types.Contains("System.Collections.Generic.IEnumerable") || isStatic,
            _ => s_rxNames.Contains(to),
        };
    }

    /// <summary>The operators System.Reactive has: the table holds those of other libraries too.</summary>
    private static readonly HashSet<string> s_rxNames = new(StringComparer.Ordinal)
    {
        "All", "Aggregate", "Any", "CombineLatest", "Concat", "First", "FirstAsync", "FirstOrDefault", "FirstOrDefaultAsync", "Last", "LastAsync",
        "LastOrDefault", "LastOrDefaultAsync", "Max", "MaxBy", "Merge", "Min", "MinBy", "Scan", "Skip", "SkipLast", "SkipUntil", "SkipWhile", "Take",
        "TakeLast", "TakeUntil", "TakeWhile", "Zip",
    };

    /// <summary>The Subscribe of System.Reactive is in System.ObservableExtensions; FSharp.Control.Reactive adds one for F# functions.</summary>
    private static bool IsReactive(FSharpFunctionUse use) =>
        use.FullName.StartsWith("System.Reactive.", StringComparison.Ordinal)
        || use.FullName.StartsWith("System.ObservableExtensions.", StringComparison.Ordinal)
        || use.Member.ApparentEnclosingEntity?.Value.TryFullName?.Value.StartsWith("System.IObservable", StringComparison.Ordinal) == true;

    /// <summary>True for a function whose result is a stream, not a list or a task.</summary>
    private static bool ReturnsStream(FSharpType function)
    {
        FSharpType type = FSharpTypes.Strip(function);
        return type.GenericArguments.Count > 0 && FSharpTypes.Name(FSharpTypes.Strip(type.GenericArguments[^1])) == "System.IObservable";
    }

    /// <summary>For <c>xs.Publish().RefCount()</c>: Publish, and the text of <c>xs</c>.</summary>
    private (string? Name, string? Source) ReceiverCall(SynExpr.App app)
    {
        if (app.funcExpr is not SynExpr.DotGet { expr: SynExpr.App receiver } || LastIdent(receiver.funcExpr) is not { } name)
        {
            return default;
        }

        string source = Text(receiver.Range)[..(Span(name.idRange).Start - Span(receiver.Range).Start)].TrimEnd();
        return (name.idText, source.EndsWith('.') ? source[..^1].TrimEnd() : null);
    }
}
