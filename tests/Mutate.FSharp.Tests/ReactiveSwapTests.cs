using System.Reflection;
using System.Text.RegularExpressions;

namespace MutateNet.FSharp.Tests;

/// <summary>The functions of FSharp.Control.Reactive that become others, against the library itself.</summary>
public sealed partial class ReactiveSwapTests
{
    private const string Module = "FSharp.Control.Reactive.Observable.";

    private static readonly Dictionary<string, FunctionSwap[]> s_swaps = FSharpSwaps.Functions
        .Where(f => f.Key.StartsWith(Module, StringComparison.Ordinal))
        .ToDictionary(f => f.Key[Module.Length..], f => f.Value, StringComparer.Ordinal);

    [Fact]
    public void Every_function_becomes_what_the_list_says()
    {
        string actual = string.Join('\n', s_swaps.OrderBy(s => s.Key, StringComparer.Ordinal).Select(s => $"{s.Key}: {string.Join(", ", s.Value.Select(v => $"{v.Id[3..]} {v.Code}"))}"));

        actual.ShouldBe(
            """
            aggregate: reduce-to-scan {M}scan
            all: all-to-any {M}exists
            amb: race-to-merge {M}merge
            ambArray: race-to-merge {M}mergeArray
            ambSeq: race-to-merge {M}mergeSeq
            catch: remove-catch (fun _ xs -> xs)
            catchWith: remove-catch (fun _ xs -> xs)
            combineLatest: combine-latest-to-zip {M}zip
            combineLatestArray: combine-latest-to-zip {M}zipArray
            combineLatestSeq: combine-latest-to-zip {M}zipSeq
            concat: concat-to-merge {M}merge
            concatArray: concat-to-merge {M}mergeArray
            concatInner: concat-to-merge {M}mergeInner
            concatSeq: concat-to-merge {M}mergeSeq
            defaultIfEmpty: remove-default-if-empty id
            defaultIfEmptyIs: remove-default-if-empty (fun _ xs -> xs)
            delay: remove-delay (fun _ xs -> xs)
            delayOn: remove-delay (fun _ _ xs -> xs)
            delaySubscription: remove-delay (fun _ xs -> xs)
            delaySubscriptionOn: remove-delay (fun _ _ xs -> xs)
            distinct: remove-distinct id
            distinctCompare: remove-distinct (fun _ xs -> xs)
            distinctKey: remove-distinct (fun _ xs -> xs)
            distinctUntilChanged: remove-distinct id
            distinctUntilChangedCompare: remove-distinct (fun _ xs -> xs)
            distinctUntilChangedKey: remove-distinct (fun _ xs -> xs)
            exists: any-to-all {M}all
            filter: remove-filter (fun _ xs -> xs)
            filteri: remove-filter (fun _ xs -> xs)
            finallyDo: remove-finally (fun _ xs -> xs)
            first: first-to-last {M}last
            firstIf: first-to-last {M}lastIf
            flatmap: merge-to-switch {M}switchMap
            iter: remove-tap (fun _ xs -> xs)
            last: last-to-first {M}first
            lastIf: last-to-first {M}firstIf
            merge: merge-to-concat {M}concat
            mergeArray: merge-to-concat {M}concatArray
            mergeInner: merge-to-concat {M}concatInner, merge-to-switch {M}switch
            mergeSeq: merge-to-concat {M}concatSeq
            observeOn: remove-scheduler (fun _ xs -> xs)
            observeOnContext: remove-scheduler (fun _ xs -> xs)
            onErrorConcat: remove-catch (fun _ xs -> xs)
            perform: remove-tap (fun _ xs -> xs)
            performFinally: remove-finally (fun _ xs -> xs)
            reduce: reduce-to-scan {M}scan
            repeat: remove-repeat id
            replay: replay-to-publish {M}publish
            replayBuffer: replay-to-publish (fun _ xs -> {M}publish xs)
            replayWindow: replay-to-publish (fun _ xs -> {M}publish xs)
            retry: remove-retry id
            retryCount: remove-retry (fun _ xs -> xs)
            sample: throttle-to-debounce {M}throttle, remove-throttle (fun _ xs -> xs)
            sampleOn: throttle-to-debounce {M}throttleOn, remove-throttle (fun _ _ xs -> xs)
            scan: scan-to-reduce {M}reduce
            skip: skip-to-take {M}take
            skipLast: skip-last-to-take-last {M}takeLast
            skipSpan: skip-to-take {M}takeSpan
            skipUntil: skip-until-to-take-until {M}takeUntilTime
            skipUntilOther: skip-until-to-take-until {M}takeUntilOther
            skipWhile: skip-while-to-take-while {M}takeWhile
            startWith: remove-start-with (fun _ xs -> xs)
            subscribeOn: remove-scheduler (fun _ xs -> xs)
            subscribeOnContext: remove-scheduler (fun _ xs -> xs)
            subscribeWithCallbacks: drop-error-handler (fun f _ g xs -> {M}subscribeWithCompletion f g xs), drop-completed-handler (fun f g _ xs -> {M}subscribeWithError f g xs)
            subscribeWithCompletion: drop-completed-handler (fun f _ xs -> {M}subscribe f xs)
            subscribeWithError: drop-error-handler (fun f _ xs -> {M}subscribe f xs)
            switch: switch-to-merge {M}mergeInner
            switchMap: switch-to-merge {M}flatmap
            synchronize: remove-scheduler id
            take: take-to-skip {M}skip, remove-take (fun _ xs -> xs)
            takeLast: take-last-to-skip-last {M}skipLast
            takeSpan: take-to-skip {M}skipSpan, remove-take (fun _ xs -> xs)
            takeUntilOther: take-until-to-skip-until {M}skipUntilOther, remove-take-until (fun _ xs -> xs)
            takeUntilTime: take-until-to-skip-until {M}skipUntil, remove-take-until (fun _ xs -> xs)
            takeWhile: take-while-to-skip-while {M}skipWhile
            throttle: debounce-to-throttle {M}sample, remove-debounce (fun _ xs -> xs)
            throttleOn: debounce-to-throttle {M}sampleOn, remove-debounce (fun _ _ xs -> xs)
            timeout: remove-timeout (fun _ xs -> xs)
            timeoutOther: remove-timeout (fun _ _ xs -> xs)
            timeoutSpan: remove-timeout (fun _ xs -> xs)
            timeoutSpanOther: remove-timeout (fun _ _ xs -> xs)
            zip: zip-to-combine-latest {M}combineLatest
            zipArray: zip-to-combine-latest {M}combineLatestArray
            zipSeq: zip-to-combine-latest {M}combineLatestSeq
            """.ReplaceLineEndings("\n"));
    }

    /// <summary>A name with a slip in it would never be found, or give a mutant that does not compile.</summary>
    [Fact]
    public void Every_function_is_one_of_the_library()
    {
        HashSet<string> library = [.. Library().Select(NameOf)];

        string[] named = [.. s_swaps.Keys, .. s_swaps.Values.SelectMany(v => v).SelectMany(v => InModule().Matches(v.Code)).Select(m => m.Groups[1].Value)];

        named.Distinct().Where(n => !library.Contains(n)).ShouldBeEmpty();
    }

    /// <summary>What replaces a function that a stream can do without takes as many arguments as the function.</summary>
    [Fact]
    public void A_removal_takes_the_arguments_of_its_function()
    {
        ILookup<string, int> arguments = Library().ToLookup(NameOf, m => m.GetParameters().Length);

        var wrong = s_swaps
            .SelectMany(s => s.Value.Where(v => v.Id.StartsWith("rx.remove-", StringComparison.Ordinal)).Select(v => (Name: s.Key, Takes: v.Code == "id" ? 1 : v.Code.Count(c => c == '_') + 1)))
            .Where(r => !arguments[r.Name].Contains(r.Takes));

        wrong.ShouldBeEmpty();
    }

    private static MethodInfo[] Library() =>
        Assembly.Load("FSharp.Control.Reactive").GetType("FSharp.Control.Reactive.ObservableModule", throwOnError: true)!.GetMethods(BindingFlags.Public | BindingFlags.Static);

    private static string NameOf(MethodInfo method) =>
        method.GetCustomAttributes().FirstOrDefault(a => a.GetType().Name == "CompilationSourceNameAttribute") is { } named
            ? (string)named.GetType().GetProperty("SourceName")!.GetValue(named)!
            : method.Name;

    [GeneratedRegex(@"\{M\}(\w+)")]
    private static partial Regex InModule();
}
