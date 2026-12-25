namespace MutateNet.Core;

/// <summary>
/// The operators of the reactive libraries for .NET (System.Reactive, R3, ReactiveUI.Primitives), with what the rx.*
/// mutators of C# and F# make of them. The other languages use the same ids for the same changes.
/// </summary>
public static class ReactiveOperators
{
    private static readonly MutatorDescriptor s_switch = Descriptor("switch-to-merge", "Switch() → Merge(): keep the older inner streams too");

    /// <summary>Inner streams: only the newest one instead of all of them.</summary>
    public static MutatorDescriptor Flatten { get; } = Descriptor("merge-to-switch", "Merge() → Switch(), SelectMany(f) → Select(f).Switch(): drop the older inner streams");

    /// <summary>A stream its subscribers share, not shared.</summary>
    public static MutatorDescriptor RemoveShare { get; } = Descriptor("remove-share", "remove Publish().RefCount(), Replay().RefCount() and Share(): every subscriber starts the source again");

    /// <summary>A subscriber that does not handle errors.</summary>
    public static MutatorDescriptor DropErrorHandler { get; } = Descriptor("drop-error-handler", "Subscribe(onNext, onError) → Subscribe(onNext)");

    /// <summary>A subscriber that does not notice the end.</summary>
    public static MutatorDescriptor DropCompletedHandler { get; } = Descriptor("drop-completed-handler", "Subscribe(onNext, onCompleted) → Subscribe(onNext)");

    /// <summary>A stream that ends as if nothing went wrong.</summary>
    public static MutatorDescriptor ErrorToCompleted { get; } = Descriptor("error-to-completed", "OnError(e) → OnCompleted()");

    /// <summary>A subscription that nobody ends.</summary>
    public static MutatorDescriptor LeakSubscription { get; } = Descriptor("leak-subscription", "subscription.DisposeWith(d) → subscription: it is never disposed");

    /// <summary>An operator and the one that takes its place. Names that no library in use has fail the type check.</summary>
    public static IReadOnlyList<(MutatorDescriptor Descriptor, (string From, string To)[] Names)> Swaps { get; } =
    [
        (Descriptor("combine-latest-to-zip", "CombineLatest(a, b) → Zip(a, b)"),
            [("CombineLatest", "Zip"), ("SyncLatest", "Pair"), ("PairLatest", "Pair"), ("FuseLatest", "Pair")]),
        (Descriptor("zip-to-combine-latest", "Zip(a, b) → CombineLatest(a, b)"),
            [("Zip", "CombineLatest"), ("ZipLatest", "CombineLatest"), ("Pair", "SyncLatest")]),
        (Descriptor("with-latest-from-to-combine-latest", "a.WithLatestFrom(b) → a.CombineLatest(b): b sends values too"),
            [("WithLatestFrom", "CombineLatest"), ("Latch", "SyncLatest")]),
        (Descriptor("merge-to-concat", "Merge(a, b) → Concat(a, b)"), [("Merge", "Concat"), ("Blend", "Chain")]),
        (Descriptor("concat-to-merge", "Concat(a, b) → Merge(a, b)"), [("Concat", "Merge"), ("Chain", "Blend")]),
        (s_switch, [("Switch", "Merge"), ("SwitchTo", "Blend"), ("SwitchMap", "FlatMap")]),
        (Flatten, [("Merge", "Switch"), ("Blend", "SwitchTo"), ("FlatMap", "SwitchMap")]),
        (Descriptor("race-to-merge", "Amb(a, b) → Merge(a, b)"), [("Amb", "Merge"), ("Race", "Merge")]),
        (Descriptor("take-to-skip", "Take(n) → Skip(n)"), [("Take", "Skip")]),
        (Descriptor("skip-to-take", "Skip(n) → Take(n)"), [("Skip", "Take")]),
        (Descriptor("take-while-to-skip-while", "TakeWhile(p) → SkipWhile(p)"), [("TakeWhile", "SkipWhile")]),
        (Descriptor("skip-while-to-take-while", "SkipWhile(p) → TakeWhile(p)"), [("SkipWhile", "TakeWhile")]),
        (Descriptor("take-until-to-skip-until", "TakeUntil(other) → SkipUntil(other)"), [("TakeUntil", "SkipUntil")]),
        (Descriptor("skip-until-to-take-until", "SkipUntil(other) → TakeUntil(other)"), [("SkipUntil", "TakeUntil")]),
        (Descriptor("take-last-to-skip-last", "TakeLast(n) → SkipLast(n)"), [("TakeLast", "SkipLast")]),
        (Descriptor("skip-last-to-take-last", "SkipLast(n) → TakeLast(n)"), [("SkipLast", "TakeLast")]),
        (Descriptor("debounce-to-throttle", "Throttle(t) → Sample(t): send while values keep coming"),
            [("Throttle", "Sample"), ("Calm", "Probe"), ("Stabilize", "Probe"), ("Debounce", "ThrottleLast")]),
        (Descriptor("throttle-to-debounce", "Sample(t) → Throttle(t): send only after a pause"),
            [("Sample", "Throttle"), ("Probe", "Calm"), ("ThrottleLast", "Debounce"), ("ThrottleFirst", "Debounce")]),
        (Descriptor("first-to-last", "FirstAsync() → LastAsync()"),
            [("First", "Last"), ("FirstOrDefault", "LastOrDefault"), ("FirstAsync", "LastAsync"), ("FirstOrDefaultAsync", "LastOrDefaultAsync")]),
        (Descriptor("last-to-first", "LastAsync() → FirstAsync()"),
            [("Last", "First"), ("LastOrDefault", "FirstOrDefault"), ("LastAsync", "FirstAsync"), ("LastOrDefaultAsync", "FirstOrDefaultAsync")]),
        (Descriptor("any-to-all", "Any(p) → All(p)"), [("Any", "All"), ("AnyAsync", "AllAsync")]),
        (Descriptor("all-to-any", "All(p) → Any(p)"), [("All", "Any"), ("AllAsync", "AnyAsync")]),
        (Descriptor("min-to-max", "Min() → Max()"), [("Min", "Max"), ("MinBy", "MaxBy"), ("MinAsync", "MaxAsync"), ("MinByAsync", "MaxByAsync")]),
        (Descriptor("max-to-min", "Max() → Min()"), [("Max", "Min"), ("MaxBy", "MinBy"), ("MaxAsync", "MinAsync"), ("MaxByAsync", "MinByAsync")]),
        (Descriptor("scan-to-reduce", "Scan(f) → Aggregate(f): only the last result"), [("Scan", "Aggregate"), ("Fold", "Reduce")]),
        (Descriptor("reduce-to-scan", "Aggregate(f) → Scan(f): every result on the way"), [("Aggregate", "Scan"), ("Reduce", "Fold")]),
        (Descriptor("replay-to-publish", "Replay() → Publish(): late subscribers miss the earlier values"), [("Replay", "Publish")]),
    ];

    /// <summary>Operators that keep the type of the stream, so the stream can do without them.</summary>
    public static IReadOnlyList<(MutatorDescriptor Descriptor, string[] Names)> Removals { get; } =
    [
        (Descriptor("remove-filter", "remove Where(p)"), ["Where", "Keep"]),
        (Descriptor("remove-distinct", "remove Distinct() and DistinctUntilChanged()"),
            ["Distinct", "DistinctBy", "DistinctUntilChanged", "DistinctUntilChangedBy", "Unique", "UniqueBy"]),
        (Descriptor("remove-debounce", "remove Throttle(t)"), ["Throttle", "Calm", "Stabilize", "Debounce"]),
        (Descriptor("remove-throttle", "remove Sample(t)"), ["Sample", "Probe", "ThrottleFirst", "ThrottleLast", "ThrottleFirstLast"]),
        (Descriptor("remove-delay", "remove Delay(t) and DelaySubscription(t)"), ["Delay", "DelaySubscription", "Shift", "DelayStart"]),
        (Descriptor("remove-start-with", "remove StartWith(x) and Prepend(x)"), ["StartWith", "Prepend", "Lead"]),
        (Descriptor("remove-append", "remove Append(x)"), ["Append"]),
        (Descriptor("remove-default-if-empty", "remove DefaultIfEmpty(x)"), ["DefaultIfEmpty"]),
        (Descriptor("remove-catch", "remove Catch(f) and OnErrorResumeNext(x)"), ["Catch", "OnErrorResumeNext", "Recover", "Rescue", "Resume"]),
        (Descriptor("remove-retry", "remove Retry(n)"), ["Retry", "RetryWhen", "Reattempt"]),
        (Descriptor("remove-repeat", "remove Repeat(n)"), ["Repeat", "RepeatWhen"]),
        (Descriptor("remove-timeout", "remove Timeout(t)"), ["Timeout", "Expire"]),
        (Descriptor("remove-tap", "remove Do(f)"), ["Do", "Tap"]),
        (Descriptor("remove-finally", "remove Finally(f)"), ["Finally"]),
        (Descriptor("remove-take", "remove Take(n)"), ["Take"]),
        (Descriptor("remove-take-until", "remove TakeUntil(other)"), ["TakeUntil"]),
        (RemoveShare, ["Share"]),
        (Descriptor("remove-scheduler", "remove ObserveOn(s), SubscribeOn(s) and Synchronize()") with { Profile = MutatorProfile.Strong },
            ["ObserveOn", "SubscribeOn", "Synchronize", "ObserveOnCurrentSynchronizationContext", "ObserveOnThreadPool", "SubscribeOnThreadPool"]),
    ];

    /// <summary>Every rx.* mutator.</summary>
    public static IReadOnlyList<MutatorDescriptor> Descriptors { get; } =
        [.. Swaps.Select(s => s.Descriptor), .. Removals.Select(r => r.Descriptor), DropErrorHandler, DropCompletedHandler, ErrorToCompleted, LeakSubscription];

    private static MutatorDescriptor Descriptor(string id, string description) => new($"rx.{id}", "rx", description);
}
