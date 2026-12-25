namespace MutateNet.FSharp.Tests;

/// <summary>The rx.* mutants of System.Reactive's methods and of the functions of FSharp.Control.Reactive.</summary>
public sealed class ReactiveMutantTests
{
    [Fact]
    public void Methods_of_System_Reactive() =>
        FSharpCode.HasMutants(
            """
            module M
            open System
            open System.Linq
            open System.Reactive.Linq
            open System.Reactive.Subjects
            let wait = TimeSpan.FromSeconds 1.0
            let combined (a: IObservable<int>) (b: IObservable<int>) (inner: IObservable<IObservable<int>>) =
                [ a.CombineLatest(b, (fun x y -> x + y)); Observable.Merge(a, b); inner.Merge(); inner.Merge(2); a.SelectMany(fun x -> b); a.SelectMany(fun x -> Seq.singleton x) ]
            let chosen (a: IObservable<int>) (b: IObservable<int>) = [ a.TakeUntil(b); a.TakeUntil(fun x -> x > 1); a.Throttle(wait); a.Throttle(fun x -> b); a.Replay(1).RefCount() ]
            let checks (a: IObservable<int>) = [ a.Any(); a.Any(fun x -> x > 1) ]
            let listen (a: IObservable<int>) (show: int -> unit) (fail: exn -> unit) = [ a.Subscribe(show); a.Subscribe(show, fail) ]
            let broken (o: IObserver<int>) (s: Subject<int>) (e: exn) =
                o.OnError e
                s.OnError(e)
            let list (xs: int list) = xs.Where(fun x -> x > 1)
            """,
            """
            rx.combine-latest-to-zip: a.CombineLatest(b, (fun x y -> x + y)) -> a.Zip(b, (fun x y -> x + y))
            rx.merge-to-concat: Observable.Merge(a, b) -> Observable.Concat(a, b)
            rx.merge-to-concat: inner.Merge() -> inner.Concat()
            rx.merge-to-switch: inner.Merge() -> inner.Switch()
            rx.merge-to-switch: a.SelectMany(fun x -> b) -> a.Select(fun x -> b).Switch()
            rx.take-until-to-skip-until: a.TakeUntil(b) -> a.SkipUntil(b)
            rx.remove-take-until: a.TakeUntil(b) -> a.AsObservable()
            rx.remove-take-until: a.TakeUntil(fun x -> x > 1) -> a.AsObservable()
            rx.debounce-to-throttle: a.Throttle(wait) -> a.Sample(wait)
            rx.remove-debounce: a.Throttle(wait) -> a.AsObservable()
            rx.remove-debounce: a.Throttle(fun x -> b) -> a.AsObservable()
            rx.remove-share: a.Replay(1).RefCount() -> a.AsObservable()
            rx.replay-to-publish: a.Replay(1) -> a.Publish()
            rx.any-to-all: a.Any(fun x -> x > 1) -> a.All(fun x -> x > 1)
            rx.drop-error-handler: a.Subscribe(show, fail) -> a.Subscribe(show)
            rx.error-to-completed: o.OnError e -> o.OnCompleted()
            rx.error-to-completed: s.OnError(e) -> s.OnCompleted()
            """,
            "rx.*");

    [Fact]
    public void Functions_of_FSharp_Control_Reactive() =>
        FSharpCode.HasMutants(
            """
            module M
            open System
            open FSharp.Control.Reactive
            let combined (a: IObservable<int>) b = a |> Observable.combineLatest b |> Observable.filter (fun (x, y) -> x > y)
            let load (a: IObservable<int>) (find: int -> IObservable<string>) = a |> Observable.throttle (TimeSpan.FromSeconds 1.0) |> Observable.switchMap find
            let safe (a: IObservable<int>) b = a |> Observable.catch b |> Observable.retry |> Observable.first
            let listen (a: IObservable<int>) show fail stop = Observable.subscribeWithCallbacks show fail stop a
            """,
            """
            rx.combine-latest-to-zip: Observable.combineLatest -> Observable.zip
            rx.remove-filter: Observable.filter -> (fun _ xs -> xs)
            rx.debounce-to-throttle: Observable.throttle -> Observable.sample
            rx.remove-debounce: Observable.throttle -> (fun _ xs -> xs)
            rx.switch-to-merge: Observable.switchMap -> Observable.flatmap
            rx.remove-catch: Observable.catch -> (fun _ xs -> xs)
            rx.remove-retry: Observable.retry -> id
            rx.first-to-last: Observable.first -> Observable.last
            rx.drop-error-handler: Observable.subscribeWithCallbacks -> (fun f _ g xs -> Observable.subscribeWithCompletion f g xs)
            rx.drop-completed-handler: Observable.subscribeWithCallbacks -> (fun f g _ xs -> Observable.subscribeWithError f g xs)
            """,
            "rx.*");

    [Fact]
    public void The_filter_of_FSharp_Core() =>
        FSharpCode.HasMutants(
            """
            module M
            let big (a: System.IObservable<int>) = a |> Observable.filter (fun x -> x > 1) |> Observable.map string
            """,
            "rx.remove-filter: Observable.filter -> (fun _ xs -> xs)",
            "rx.*");

    [Fact]
    public void Methods_called_without_what_they_belong_to_and_a_shared_stream_from_elsewhere() =>
        FSharpCode.HasMutants(
            """
            module M
            open System
            open System.Reactive.Linq
            open System.Reactive.Subjects
            open type System.Math
            let most (a: int) = Max(a, 1)
            let shared (a: IConnectableObservable<int>) = a.RefCount()
            """,
            "",
            "rx.*");

    /// <summary>Each operator System.Reactive has: a name with a slip in it would lose its mutants.</summary>
    [Fact]
    public void Every_operator_of_System_Reactive_that_becomes_another() =>
        FSharpCode.HasMutants(
            """
            module M
            open System
            open System.Reactive.Concurrency
            open System.Reactive.Linq
            let wait = TimeSpan.FromSeconds 1.0
            let pairs (a: IObservable<int>) (b: IObservable<int>) (inner: IObservable<IObservable<int>>) =
                [ a.Zip(b, (fun x y -> x + y)); a.Concat(b); inner.Switch(); a.Amb(b); a.Merge(b, Scheduler.Default); a.SkipUntil(b) ]
            let parts (a: IObservable<int>) =
                [ a.Skip(1); a.TakeWhile(fun x -> x > 1); a.SkipWhile(fun x -> x > 1); a.TakeLast(1); a.SkipLast(1); a.TakeUntil(DateTimeOffset.Now); a.Sample(wait) ]
            let single (a: IObservable<int>) =
                [ a.FirstAsync(); a.FirstOrDefaultAsync(); a.LastAsync(); a.LastOrDefaultAsync(); a.Max(); a.Min() ]
            let blocking (a: IObservable<int>) = [ a.First(); a.FirstOrDefault(); a.Last(); a.LastOrDefault() ]
            let extremes (a: IObservable<int>) = [ a.MaxBy(fun x -> -x); a.MinBy(fun x -> -x) ]
            let folds (a: IObservable<int>) = [ a.Scan(fun x y -> x + y); a.Aggregate(fun x y -> x + y) ]
            let all (a: IObservable<int>) = a.All(fun x -> x > 1)
            let kept (a: IObservable<int>) = a.Replay()
            let chosen (a: IObservable<int>) = a.Replay(fun (xs: IObservable<int>) -> xs)
            let others (a: IObservable<int>) (b: IObservable<int>) = a.WithLatestFrom(b, (fun x y -> x + y))
            """,
            """
            rx.zip-to-combine-latest: a.Zip(b, (fun x y -> x + y)) -> a.CombineLatest(b, (fun x y -> x + y))
            rx.concat-to-merge: a.Concat(b) -> a.Merge(b)
            rx.switch-to-merge: inner.Switch() -> inner.Merge()
            rx.race-to-merge: a.Amb(b) -> a.Merge(b)
            rx.skip-until-to-take-until: a.SkipUntil(b) -> a.TakeUntil(b)
            rx.skip-to-take: a.Skip(1) -> a.Take(1)
            rx.take-while-to-skip-while: a.TakeWhile(fun x -> x > 1) -> a.SkipWhile(fun x -> x > 1)
            rx.skip-while-to-take-while: a.SkipWhile(fun x -> x > 1) -> a.TakeWhile(fun x -> x > 1)
            rx.take-last-to-skip-last: a.TakeLast(1) -> a.SkipLast(1)
            rx.skip-last-to-take-last: a.SkipLast(1) -> a.TakeLast(1)
            rx.take-until-to-skip-until: a.TakeUntil(DateTimeOffset.Now) -> a.SkipUntil(DateTimeOffset.Now)
            rx.remove-take-until: a.TakeUntil(DateTimeOffset.Now) -> a.AsObservable()
            rx.throttle-to-debounce: a.Sample(wait) -> a.Throttle(wait)
            rx.remove-throttle: a.Sample(wait) -> a.AsObservable()
            rx.first-to-last: a.FirstAsync() -> a.LastAsync()
            rx.first-to-last: a.FirstOrDefaultAsync() -> a.LastOrDefaultAsync()
            rx.last-to-first: a.LastAsync() -> a.FirstAsync()
            rx.last-to-first: a.LastOrDefaultAsync() -> a.FirstOrDefaultAsync()
            rx.max-to-min: a.Max() -> a.Min()
            rx.min-to-max: a.Min() -> a.Max()
            rx.first-to-last: a.First() -> a.Last()
            rx.first-to-last: a.FirstOrDefault() -> a.LastOrDefault()
            rx.last-to-first: a.Last() -> a.First()
            rx.last-to-first: a.LastOrDefault() -> a.FirstOrDefault()
            rx.max-to-min: a.MaxBy(fun x -> -x) -> a.MinBy(fun x -> -x)
            rx.min-to-max: a.MinBy(fun x -> -x) -> a.MaxBy(fun x -> -x)
            rx.scan-to-reduce: a.Scan(fun x y -> x + y) -> a.Aggregate(fun x y -> x + y)
            rx.reduce-to-scan: a.Aggregate(fun x y -> x + y) -> a.Scan(fun x y -> x + y)
            rx.all-to-any: a.All(fun x -> x > 1) -> a.Any(fun x -> x > 1)
            rx.replay-to-publish: a.Replay() -> a.Publish()
            rx.with-latest-from-to-combine-latest: a.WithLatestFrom(b, (fun x y -> x + y)) -> a.CombineLatest(b, (fun x y -> x + y))
            """,
            "rx.*");

    /// <summary>An overload that its twin does not have stays as it is.</summary>
    [Fact]
    public void Overloads_that_only_one_of_two_operators_has() =>
        FSharpCode.HasMutants(
            """
            module M
            open System
            open System.Collections.Generic
            open System.Reactive.Concurrency
            open System.Reactive.Linq
            let listed (a: IObservable<int>) (list: IEnumerable<int>) = a.Zip(list, (fun x y -> x + y))
            let streams (list: IEnumerable<IObservable<int>>) = Observable.Zip(list)
            let several (inner: IObservable<IObservable<int>>) = Observable.Merge(inner)
            let by (a: IObservable<int>) (b: IObservable<int>) = a.Sample(b)
            let late (a: IObservable<int>) = a.SkipUntil(DateTimeOffset.Now)
            let flat (a: IObservable<int>) (b: IObservable<int>) = System.Reactive.Linq.Observable.SelectMany(a, (fun (x: int) -> b))
            let some (a: IObservable<int>) = System.Reactive.Linq.Observable.Take(a, 1)
            let until (a: IObservable<int>) = a.TakeUntil(DateTimeOffset.Now, Scheduler.Default)
            let below (a: IObservable<int>) =
                a
                    .Do(fun x -> ())
            """,
            """
            rx.zip-to-combine-latest: Observable.Zip(list) -> Observable.CombineLatest(list)
            rx.merge-to-concat: Observable.Merge(inner) -> Observable.Concat(inner)
            rx.remove-throttle: a.Sample(b) -> a.AsObservable()
            rx.skip-until-to-take-until: a.SkipUntil(DateTimeOffset.Now) -> a.TakeUntil(DateTimeOffset.Now)
            rx.take-to-skip: System.Reactive.Linq.Observable.Take(a, 1) -> System.Reactive.Linq.Observable.Skip(a, 1)
            rx.take-until-to-skip-until: a.TakeUntil(DateTimeOffset.Now, Scheduler.Default) -> a.SkipUntil(DateTimeOffset.Now, Scheduler.Default)
            rx.remove-take-until: a.TakeUntil(DateTimeOffset.Now, Scheduler.Default) -> a.AsObservable()
            rx.remove-tap: a\n        .Do(fun x -> ()) -> a.AsObservable()
            """,
            "rx.*");

    [Fact]
    public void Every_operator_a_stream_can_do_without() =>
        FSharpCode.HasMutants(
            """
            module M
            open System
            open System.Reactive.Concurrency
            open System.Reactive.Linq
            let wait = TimeSpan.FromSeconds 1.0
            let all (a: IObservable<int>) (b: IObservable<int>) =
                [ a.Where(fun x -> x > 1); a.Distinct(); a.DistinctUntilChanged(); a.Delay(wait); a.DelaySubscription(wait); a.StartWith(1)
                  a.Prepend(1); a.Append(1); a.DefaultIfEmpty(1); a.Catch(b); a.OnErrorResumeNext(b); a.Retry(2); a.Repeat(2); a.Timeout(wait)
                  a.Do(fun x -> ()); a.Finally(fun () -> ()); a.Take(1); a.ObserveOn(Scheduler.Default); a.SubscribeOn(Scheduler.Default); a.Synchronize() ]
            let made = Observable.Repeat(1, 2)
            """,
            """
            rx.remove-filter: a.Where(fun x -> x > 1) -> a.AsObservable()
            rx.remove-distinct: a.Distinct() -> a.AsObservable()
            rx.remove-distinct: a.DistinctUntilChanged() -> a.AsObservable()
            rx.remove-delay: a.Delay(wait) -> a.AsObservable()
            rx.remove-delay: a.DelaySubscription(wait) -> a.AsObservable()
            rx.remove-start-with: a.StartWith(1) -> a.AsObservable()
            rx.remove-start-with: a.Prepend(1) -> a.AsObservable()
            rx.remove-append: a.Append(1) -> a.AsObservable()
            rx.remove-default-if-empty: a.DefaultIfEmpty(1) -> a.AsObservable()
            rx.remove-catch: a.Catch(b) -> a.AsObservable()
            rx.remove-catch: a.OnErrorResumeNext(b) -> a.AsObservable()
            rx.remove-retry: a.Retry(2) -> a.AsObservable()
            rx.remove-repeat: a.Repeat(2) -> a.AsObservable()
            rx.remove-timeout: a.Timeout(wait) -> a.AsObservable()
            rx.remove-tap: a.Do(fun x -> ()) -> a.AsObservable()
            rx.remove-finally: a.Finally(fun () -> ()) -> a.AsObservable()
            rx.take-to-skip: a.Take(1) -> a.Skip(1)
            rx.remove-take: a.Take(1) -> a.AsObservable()
            rx.remove-scheduler: a.ObserveOn(Scheduler.Default) -> a.AsObservable()
            rx.remove-scheduler: a.SubscribeOn(Scheduler.Default) -> a.AsObservable()
            rx.remove-scheduler: a.Synchronize() -> a.AsObservable()
            """,
            "rx.*");

    /// <summary>What a subscriber drops, and only from the subscriptions of the reactive libraries.</summary>
    [Fact]
    public void Subscribers_and_observers() =>
        FSharpCode.HasMutants(
            """
            module M
            open System
            open System.Reactive
            open System.Reactive.Disposables
            open System.Reactive.Disposables.Fluent
            open FSharp.Control.Reactive
            type Feed() =
                member _.Subscribe(onNext: int -> unit, onError: exn -> unit) = ()
                member _.OnError(e: exn) = ()
                member _.DisposeWith(d: CompositeDisposable) = d
            let subscribe (a: IObservable<int>) (show: Action<int>) (fail: Action<exn>) (stop: Action) =
                [ a.Subscribe(show, fail, stop); a.Subscribe(show, stop); a.Subscribe(show, onError = fail) ]
            let functions (a: IObservable<int>) (show: int -> unit) (fail: exn -> unit) (stop: unit -> unit) = a.Subscribe(show, fail, stop)
            let ended (s: IDisposable) (all: CompositeDisposable) = s.DisposeWith(all)
            let named (a: IObservable<int>) (show: Action<int>) (stop: Action) = ObservableExtensions.Subscribe(a, show, stop)
            let observed (o: ObserverBase<int>) (e: exn) = o.OnError(e)
            let own (f: Feed) (d: CompositeDisposable) (e: exn) =
                f.Subscribe(ignore, ignore)
                f.OnError(e)
                f.DisposeWith(d)
            """,
            """
            rx.drop-error-handler: a.Subscribe(show, fail, stop) -> a.Subscribe(show, stop)
            rx.drop-completed-handler: a.Subscribe(show, fail, stop) -> a.Subscribe(show, fail)
            rx.drop-completed-handler: a.Subscribe(show, stop) -> a.Subscribe(show)
            rx.drop-error-handler: a.Subscribe(show, fail, stop) -> a.Subscribe(show, stop)
            rx.drop-completed-handler: a.Subscribe(show, fail, stop) -> a.Subscribe(show, fail)
            rx.leak-subscription: s.DisposeWith(all) -> s
            rx.drop-completed-handler: ObservableExtensions.Subscribe(a, show, stop) -> ObservableExtensions.Subscribe(a, show)
            rx.error-to-completed: o.OnError(e) -> o.OnCompleted()
            """,
            "rx.*");

    [Fact]
    public void Shared_streams() =>
        FSharpCode.HasMutants(
            """
            module M
            open System
            open System.Reactive.Linq
            let published (a: IObservable<int>) = a.Publish().RefCount()
            let spaced (a: IObservable<int>) = a . Publish() . RefCount()
            let called (a: unit -> IObservable<int>) = a().Publish().RefCount()
            let counted (a: IObservable<int>) = a.Publish().RefCount(2)
            let multicast (a: IObservable<int>) (s: System.Reactive.Subjects.ISubject<int, int>) = a.Multicast(s).RefCount()
            let qualified (a: IObservable<int>) = Observable.Publish(a).RefCount()
            let publish (a: IObservable<int>) = a.Publish()
            let own (a: IObservable<int>) = publish(a).RefCount()
            """,
            """
            rx.remove-share: a.Publish().RefCount() -> a.AsObservable()
            rx.remove-share: a . Publish() . RefCount() -> a.AsObservable()
            rx.remove-share: a().Publish().RefCount() -> a().AsObservable()
            """,
            "rx.*");
}
