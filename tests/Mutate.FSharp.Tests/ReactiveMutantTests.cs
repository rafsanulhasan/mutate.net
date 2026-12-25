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
}
