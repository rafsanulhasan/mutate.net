using MutateNet.Core;

namespace MutateNet.FSharp;

/// <summary>The functions and methods that are swapped for another.</summary>
internal static class FSharpSwaps
{
    // The same math table as the C# module; the functions FSharp.Core has go by their lower-case names too.
    private static readonly (string From, string[] To)[] s_math =
    [
        ("Floor", ["Ceiling"]), ("Ceiling", ["Floor"]), ("Min", ["Max"]), ("Max", ["Min"]),
        ("MinMagnitude", ["MaxMagnitude"]), ("MaxMagnitude", ["MinMagnitude"]),
        ("Exp", ["Log"]), ("Log", ["Exp", "Pow"]), ("Pow", ["Log"]),
        ("Sin", ["Sinh", "Cos", "Tan"]), ("Cos", ["Cosh", "Sin", "Tan"]), ("Tan", ["Tanh", "Cos", "Sin"]),
        ("Sinh", ["Sin", "Cosh", "Tanh"]), ("Cosh", ["Cos", "Sinh", "Tanh"]), ("Tanh", ["Tan", "Cosh", "Sinh"]),
        ("Asin", ["Asinh", "Acos", "Atan"]), ("Acos", ["Acosh", "Asin", "Atan"]), ("Atan", ["Atanh", "Acos", "Asin"]),
        ("Asinh", ["Asin", "Acosh", "Atanh"]), ("Acosh", ["Acos", "Asinh", "Atanh"]), ("Atanh", ["Atan", "Acosh", "Asinh"]),
        ("BitIncrement", ["BitDecrement"]), ("BitDecrement", ["BitIncrement"]),
        ("ReciprocalEstimate", ["ReciprocalSqrtEstimate"]), ("ReciprocalSqrtEstimate", ["ReciprocalEstimate", "Sqrt"]),
    ];

    private static readonly Dictionary<string, string> s_coreMath = new(StringComparer.Ordinal)
    {
        ["Floor"] = "floor", ["Ceiling"] = "ceil", ["Min"] = "min", ["Max"] = "max", ["Exp"] = "exp", ["Log"] = "log",
        ["Sin"] = "sin", ["Cos"] = "cos", ["Tan"] = "tan", ["Sinh"] = "sinh", ["Cosh"] = "cosh", ["Tanh"] = "tanh",
        ["Asin"] = "asin", ["Acos"] = "acos", ["Atan"] = "atan",
    };

    private static readonly (string From, string To)[] s_stringPairs =
    [
        ("StartsWith", "EndsWith"), ("TrimStart", "TrimEnd"), ("ToUpper", "ToLower"), ("ToUpperInvariant", "ToLowerInvariant"),
        ("PadLeft", "PadRight"), ("IndexOf", "LastIndexOf"), ("IndexOfAny", "LastIndexOfAny"),
    ];

    private static readonly (string From, string To)[] s_linqPairs =
    [
        ("First", "Last"), ("FirstOrDefault", "LastOrDefault"), ("Any", "All"), ("OrderBy", "OrderByDescending"),
        ("ThenBy", "ThenByDescending"), ("Order", "OrderDescending"), ("Skip", "Take"), ("SkipWhile", "TakeWhile"),
        ("SkipLast", "TakeLast"), ("Min", "Max"), ("MinBy", "MaxBy"), ("Union", "Intersect"), ("UnionBy", "IntersectBy"),
        ("Concat", "Except"), ("Prepend", "Append"), ("ElementAt", "ElementAtOrDefault"),
    ];

    private static readonly (string From, string To)[] s_linqOneWay =
    [
        ("First", "FirstOrDefault"), ("FirstOrDefault", "First"), ("Last", "LastOrDefault"), ("LastOrDefault", "Last"),
        ("Single", "SingleOrDefault"), ("SingleOrDefault", "Single"), ("Sum", "Max"), ("Average", "Min"), ("Count", "Sum"),
        ("Distinct", "AsEnumerable"), ("Reverse", "AsEnumerable"),
    ];

    /// <summary>Pairs of List, Seq and Array functions, with the LINQ operators they correspond to.</summary>
    private static readonly (string A, string B, string LinqA, string LinqB)[] s_collectionPairs =
    [
        ("head", "last", "First", "Last"), ("tryHead", "tryLast", "FirstOrDefault", "LastOrDefault"),
        ("find", "findBack", "First", "Last"), ("tryFind", "tryFindBack", "FirstOrDefault", "LastOrDefault"),
        ("exists", "forall", "Any", "All"), ("sortBy", "sortByDescending", "OrderBy", "OrderByDescending"),
        ("sort", "sortDescending", "Order", "OrderDescending"), ("skip", "take", "Skip", "Take"),
        ("skipWhile", "takeWhile", "SkipWhile", "TakeWhile"), ("min", "max", "Min", "Max"), ("minBy", "maxBy", "MinBy", "MaxBy"),
    ];

    private static readonly (string From, string To, string Id)[] s_reactiveSwaps =
    [
        ("combineLatest", "zip", "combine-latest-to-zip"), ("combineLatestSeq", "zipSeq", "combine-latest-to-zip"), ("combineLatestArray", "zipArray", "combine-latest-to-zip"),
        ("zip", "combineLatest", "zip-to-combine-latest"), ("zipSeq", "combineLatestSeq", "zip-to-combine-latest"), ("zipArray", "combineLatestArray", "zip-to-combine-latest"),
        ("mergeSeq", "concatSeq", "merge-to-concat"), ("mergeArray", "concatArray", "merge-to-concat"), ("mergeInner", "concatInner", "merge-to-concat"),
        ("concat", "merge", "concat-to-merge"), ("concatSeq", "mergeSeq", "concat-to-merge"), ("concatArray", "mergeArray", "concat-to-merge"), ("concatInner", "mergeInner", "concat-to-merge"),
        ("switch", "mergeInner", "switch-to-merge"), ("switchMap", "flatmap", "switch-to-merge"),
        ("mergeInner", "switch", "merge-to-switch"), ("flatmap", "switchMap", "merge-to-switch"),
        ("amb", "merge", "race-to-merge"), ("ambSeq", "mergeSeq", "race-to-merge"), ("ambArray", "mergeArray", "race-to-merge"),
        ("take", "skip", "take-to-skip"), ("takeSpan", "skipSpan", "take-to-skip"), ("skip", "take", "skip-to-take"), ("skipSpan", "takeSpan", "skip-to-take"),
        ("takeWhile", "skipWhile", "take-while-to-skip-while"), ("skipWhile", "takeWhile", "skip-while-to-take-while"),
        ("takeUntilOther", "skipUntilOther", "take-until-to-skip-until"), ("skipUntilOther", "takeUntilOther", "skip-until-to-take-until"),
        ("takeUntilTime", "skipUntil", "take-until-to-skip-until"), ("skipUntil", "takeUntilTime", "skip-until-to-take-until"),
        ("takeLast", "skipLast", "take-last-to-skip-last"), ("skipLast", "takeLast", "skip-last-to-take-last"),
        ("throttle", "sample", "debounce-to-throttle"), ("throttleOn", "sampleOn", "debounce-to-throttle"),
        ("sample", "throttle", "throttle-to-debounce"), ("sampleOn", "throttleOn", "throttle-to-debounce"),
        ("first", "last", "first-to-last"), ("firstIf", "lastIf", "first-to-last"), ("last", "first", "last-to-first"), ("lastIf", "firstIf", "last-to-first"),
        ("exists", "all", "any-to-all"), ("all", "exists", "all-to-any"),
        ("scan", "reduce", "scan-to-reduce"), ("reduce", "scan", "reduce-to-scan"), ("aggregate", "scan", "reduce-to-scan"),
        ("replay", "publish", "replay-to-publish"),
    ];

    /// <summary>Functions that a stream can do without, and how many arguments they take before the stream.</summary>
    private static readonly (string Id, int Arguments, string[] Names)[] s_reactiveRemovals =
    [
        ("remove-filter", 1, ["filter", "filteri"]),
        ("remove-distinct", 0, ["distinct", "distinctUntilChanged"]),
        ("remove-distinct", 1, ["distinctKey", "distinctCompare", "distinctUntilChangedKey", "distinctUntilChangedCompare"]),
        ("remove-debounce", 1, ["throttle"]), ("remove-debounce", 2, ["throttleOn"]),
        ("remove-throttle", 1, ["sample"]), ("remove-throttle", 2, ["sampleOn"]),
        ("remove-delay", 1, ["delay", "delaySubscription"]), ("remove-delay", 2, ["delayOn", "delaySubscriptionOn"]),
        ("remove-start-with", 1, ["startWith"]),
        ("remove-default-if-empty", 0, ["defaultIfEmpty"]), ("remove-default-if-empty", 1, ["defaultIfEmptyIs"]),
        ("remove-catch", 1, ["catch", "catchWith", "onErrorConcat"]),
        ("remove-retry", 0, ["retry"]), ("remove-retry", 1, ["retryCount"]),
        ("remove-repeat", 0, ["repeat"]),
        ("remove-timeout", 1, ["timeout", "timeoutSpan"]), ("remove-timeout", 2, ["timeoutOther", "timeoutSpanOther"]),
        ("remove-tap", 1, ["iter", "perform"]),
        ("remove-finally", 1, ["finallyDo", "performFinally"]),
        ("remove-take", 1, ["take", "takeSpan"]),
        ("remove-take-until", 1, ["takeUntilOther", "takeUntilTime"]),
        ("remove-scheduler", 0, ["synchronize"]), ("remove-scheduler", 1, ["observeOn", "observeOnContext", "subscribeOn", "subscribeOnContext"]),
    ];

    /// <summary>
    /// Functions of the collection modules and of FSharp.Core that become another function: by full name, the id, what a
    /// reader sees and the code. <c>{M}</c> in the code is the module as the source wrote it (<c>List.</c>).
    /// </summary>
    public static IReadOnlyDictionary<string, FunctionSwap[]> Functions { get; } = BuildFunctions();

    /// <summary>Methods that become another method of the same type: by full name, the id and the new name.</summary>
    public static IReadOnlyDictionary<string, (string Id, string From, string To)[]> Methods { get; } = BuildMethods();

    private static string LinqId(string from, string to) =>
        to == "AsEnumerable" ? $"linq.remove-{from.ToLowerInvariant()}" : $"linq.{from.ToLowerInvariant()}-to-{to.ToLowerInvariant()}";

    private static Dictionary<string, FunctionSwap[]> BuildFunctions()
    {
        var functions = new Dictionary<string, List<FunctionSwap>>(StringComparer.Ordinal);
        void Add(string name, FunctionSwap swap)
        {
            if (!functions.TryGetValue(name, out List<FunctionSwap>? list))
            {
                functions[name] = list = [];
            }

            list.Add(swap);
        }

        foreach (string module in (string[])["List", "Seq", "Array"])
        {
            string prefix = $"Microsoft.FSharp.Collections.{module}.";
            void Swap(string from, string to, string linqFrom, string linqTo) =>
                Add(prefix + from, new FunctionSwap(LinqId(linqFrom, linqTo), "{M}" + to) { Description = $"{module}.{from}, {linqFrom}() → {module}.{to}, {linqTo}()" });
            void Rewrite(string from, string linqFrom, string linqTo, string code, SwapNeeds needs = SwapNeeds.Nothing) =>
                Add(prefix + from, new FunctionSwap(LinqId(linqFrom, linqTo), code, needs)
                {
                    Description = linqTo == "AsEnumerable" ? $"remove {module}.{from}, {linqFrom}()" : $"{module}.{from}, {linqFrom}() → {linqTo}()",
                });

            foreach ((string a, string b, string linqA, string linqB) in s_collectionPairs)
            {
                Swap(a, b, linqA, linqB);
                Swap(b, a, linqB, linqA);
            }

            // A throwing function to its default-returning twin and back.
            const string orDefault = " with Some x -> x | None -> " + FSharpMutators.Default + ")";
            Rewrite("head", "First", "FirstOrDefault", "(fun xs -> match {M}tryHead xs" + orDefault);
            Rewrite("last", "Last", "LastOrDefault", "(fun xs -> match {M}tryLast xs" + orDefault);
            Rewrite("exactlyOne", "Single", "SingleOrDefault", "(fun xs -> match {M}tryExactlyOne xs" + orDefault);
            Rewrite("find", "First", "FirstOrDefault", "(fun f xs -> match {M}tryFind f xs" + orDefault);
            Rewrite("item", "ElementAt", "ElementAtOrDefault", "(fun i xs -> match {M}tryItem i xs" + orDefault);
            Rewrite("tryHead", "FirstOrDefault", "First", "(fun xs -> Some ({M}head xs))");
            Rewrite("tryLast", "LastOrDefault", "Last", "(fun xs -> Some ({M}last xs))");
            Rewrite("tryExactlyOne", "SingleOrDefault", "Single", "(fun xs -> Some ({M}exactlyOne xs))");
            Rewrite("tryFind", "FirstOrDefault", "First", "(fun f xs -> Some ({M}find f xs))");
            Rewrite("tryItem", "ElementAtOrDefault", "ElementAt", "(fun i xs -> Some ({M}item i xs))");

            Rewrite("sum", "Sum", "Max", "{M}max", SwapNeeds.KnownType);
            Rewrite("sumBy", "Sum", "Max", "(fun f xs -> {M}max ({M}map f xs))", SwapNeeds.KnownType);
            Rewrite("average", "Average", "Min", "{M}min", SwapNeeds.KnownType);
            Rewrite("averageBy", "Average", "Min", "(fun f xs -> {M}min ({M}map f xs))", SwapNeeds.KnownType);
            Rewrite("length", "Count", "Sum", "(fun xs -> int ({M}sum xs))", SwapNeeds.Number);
            Rewrite("distinct", "Distinct", "AsEnumerable", "{M}map id");
            Rewrite("rev", "Reverse", "AsEnumerable", "{M}map id");
            Rewrite("append", "Concat", "Except", "(fun xs ys -> {M}except ys xs)", SwapNeeds.KnownType);
            Rewrite("except", "Except", "Concat", "(fun xs ys -> {M}append ys ({M}ofSeq xs))");
        }

        // Seq has no ofSeq; the excluded items are a seq already.
        functions["Microsoft.FSharp.Collections.Seq.except"] = [new FunctionSwap("linq.except-to-concat", "(fun xs ys -> {M}append ys xs)")];
        functions["Microsoft.FSharp.Collections.Set.union"] = [new FunctionSwap("linq.union-to-intersect", "{M}intersect") { Description = "Set.union, Union() → Set.intersect, Intersect()" }];
        functions["Microsoft.FSharp.Collections.Set.intersect"] = [new FunctionSwap("linq.intersect-to-union", "{M}union") { Description = "Set.intersect, Intersect() → Set.union, Union()" }];
        foreach (string owner in (string[])["Collections.Set", "Collections.Map", "Core.String"])
        {
            functions[$"Microsoft.FSharp.{owner}.exists"] = [new FunctionSwap("linq.any-to-all", "{M}forall")];
            functions[$"Microsoft.FSharp.{owner}.forall"] = [new FunctionSwap("linq.all-to-any", "{M}exists")];
        }

        foreach ((string from, string[] targets) in s_math.Where(m => s_coreMath.ContainsKey(m.From)))
        {
            string name = s_coreMath[from];
            functions[$"Microsoft.FSharp.Core.Operators.{name}"] =
            [
                .. targets.Where(s_coreMath.ContainsKey).Select(to => new FunctionSwap(
                    $"math.{from.ToLowerInvariant()}-to-{to.ToLowerInvariant()}", "{M}" + s_coreMath[to])
                {
                    Description = $"{name}, Math.{from}() → {s_coreMath[to]}, Math.{to}()",
                }),
            ];
        }

        functions["Microsoft.FSharp.Core.Operators.defaultArg"] =
            [new FunctionSwap("null.coalesce-left", "(fun a _ -> Option.get a)"), new FunctionSwap("null.coalesce-right", "(fun _ b -> b)")];
        foreach (string module in (string[])["Option", "ValueOption"])
        {
            functions[$"Microsoft.FSharp.Core.{module}.defaultValue"] =
                [new FunctionSwap("null.coalesce-left", "(fun _ a -> {M}get a)"), new FunctionSwap("null.coalesce-right", "(fun b _ -> b)")];
            functions[$"Microsoft.FSharp.Core.{module}.defaultWith"] =
                [new FunctionSwap("null.coalesce-left", "(fun _ a -> {M}get a)"), new FunctionSwap("null.coalesce-right", "(fun b _ -> b ())")];
        }

        AddReactive(functions);
        return functions.ToDictionary(f => f.Key, f => f.Value.ToArray(), StringComparer.Ordinal);
    }

    /// <summary>
    /// The functions on streams of FSharp.Control.Reactive (and <c>Observable.filter</c>, which FSharp.Core has too), with the
    /// stream as their last argument. System.Reactive's methods are in the finder, as they need their arguments' types.
    /// </summary>
    private static void AddReactive(Dictionary<string, List<FunctionSwap>> functions)
    {
        const string module = "FSharp.Control.Reactive.Observable.";
        void Add(string name, string id, string code)
        {
            if (!functions.TryGetValue(module + name, out List<FunctionSwap>? list))
            {
                functions[module + name] = list = [];
            }

            id = "rx." + id;
            list.Add(new FunctionSwap(id, code));
        }

        foreach ((string from, string to, string id) in s_reactiveSwaps)
        {
            Add(from, id, "{M}" + to);
        }

        foreach ((string id, int arguments, string[] names) in s_reactiveRemovals)
        {
            foreach (string name in names)
            {
                Add(name, id, arguments == 0 ? "id" : $"(fun {string.Concat(Enumerable.Repeat("_ ", arguments))}xs -> xs)");
            }
        }

        Add("merge", "merge-to-concat", "{M}concat");
        Add("replayBuffer", "replay-to-publish", "(fun _ xs -> {M}publish xs)");
        Add("replayWindow", "replay-to-publish", "(fun _ xs -> {M}publish xs)");
        Add("subscribeWithError", "drop-error-handler", "(fun f _ xs -> {M}subscribe f xs)");
        Add("subscribeWithCompletion", "drop-completed-handler", "(fun f _ xs -> {M}subscribe f xs)");
        Add("subscribeWithCallbacks", "drop-error-handler", "(fun f _ g xs -> {M}subscribeWithCompletion f g xs)");
        Add("subscribeWithCallbacks", "drop-completed-handler", "(fun f g _ xs -> {M}subscribeWithError f g xs)");
        functions["Microsoft.FSharp.Control.Observable.filter"] = [new FunctionSwap("rx.remove-filter", "(fun _ xs -> xs)")];
    }

    private static Dictionary<string, (string Id, string From, string To)[]> BuildMethods()
    {
        var methods = new List<(string Name, string Id, string From, string To)>();
        foreach ((string from, string to) in s_stringPairs.SelectMany(p => new[] { p, (p.To, p.From) }))
        {
            methods.Add(("System.String." + from, $"string.{from.ToLowerInvariant()}-to-{to.ToLowerInvariant()}", from, to));
        }

        foreach ((string from, string[] targets) in s_math)
        {
            foreach (string to in targets)
            {
                methods.Add(("System.Math." + from, $"math.{from.ToLowerInvariant()}-to-{to.ToLowerInvariant()}", from, to));
                methods.Add(("System.MathF." + from, $"math.{from.ToLowerInvariant()}-to-{to.ToLowerInvariant()}", from, to));
            }
        }

        foreach ((string from, string to) in s_linqPairs.SelectMany(p => new[] { p, (p.To, p.From) }).Concat(s_linqOneWay))
        {
            methods.Add(("System.Linq.Enumerable." + from, LinqId(from, to), from, to));
            methods.Add(("System.Linq.Queryable." + from, LinqId(from, to), from, to));
        }

        return methods.GroupBy(m => m.Name, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Select(m => (m.Id, m.From, m.To)).ToArray(), StringComparer.Ordinal);
    }
}
