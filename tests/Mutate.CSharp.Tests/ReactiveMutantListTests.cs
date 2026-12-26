namespace MutateNet.CSharp.Tests;

/// <summary>What the rx.* and reactiveui.* mutators make of the real System.Reactive and R3, and of the forms they leave alone.</summary>
public sealed class ReactiveMutantListTests
{
    [Fact]
    public void Operators_that_combine_streams() => Rx(
        """
        public class Streams(IObservable<int> a, IObservable<int> b, IObservable<IObservable<int>> inner)
        {
            public IObservable<int> Latest() => a.CombineLatest(b, (x, y) => x + y);
            public IObservable<int> Pairs() => a.Zip(b, (x, y) => x + y);
            public IObservable<int> With() => a.WithLatestFrom(b, (x, y) => x + y);
            public IObservable<int> Both() => Observable.Merge(a, b);
            public IObservable<int> InTurn() => a.Concat(b);
            public IObservable<int> Newest() => inner.Switch();
            public IObservable<int> Every() => inner.Merge();
            public IObservable<int> First() => a.Amb(b);
            public IObservable<int> Load() => a.SelectMany(Find);
            public IObservable<int> LoadTwo() => a.SelectMany(x => Find(x), (x, y) => x + y);
            public IObservable<int> Flat() => a.SelectMany(x => new[] { x });
            private IObservable<int> Find(int id) => b;
        }
        """,
        """
        rx.combine-latest-to-zip: a.CombineLatest(b, (x, y) => x + y) => a.Zip(b, (x, y) => x + y)
        rx.zip-to-combine-latest: a.Zip(b, (x, y) => x + y) => a.CombineLatest(b, (x, y) => x + y)
        rx.with-latest-from-to-combine-latest: a.WithLatestFrom(b, (x, y) => x + y) => a.CombineLatest(b, (x, y) => x + y)
        rx.merge-to-concat: Observable.Merge(a, b) => Observable.Concat(a, b)
        rx.concat-to-merge: a.Concat(b) => a.Merge(b)
        rx.switch-to-merge: inner.Switch() => inner.Merge()
        rx.merge-to-concat: inner.Merge() => inner.Concat()
        rx.merge-to-switch: inner.Merge() => inner.Switch()
        rx.race-to-merge: a.Amb(b) => a.Merge(b)
        rx.merge-to-switch: a.SelectMany(Find) => a.Select(Find).Switch()
        """);

    [Fact]
    public void Operators_that_choose_values() => Rx(
        """
        public class Streams(IObservable<int> a, IObservable<int> b)
        {
            public IObservable<int> Some() => a.Take(3).Skip(1);
            public IObservable<int> While() => a.TakeWhile(x => x > 0).SkipWhile(x => x < 5);
            public IObservable<int> Until() => a.TakeUntil(b).SkipUntil(b);
            public IObservable<int> Ends() => a.TakeLast(2).SkipLast(1);
            public IObservable<int> One() => a.FirstAsync().Concat(a.LastOrDefaultAsync());
            public IObservable<bool> Check() => a.Any(x => x > 1).Concat(a.All(x => x > 1)).Concat(a.Any());
            public IObservable<int> Edge() => a.Min().Concat(a.Max());
            public IObservable<int> Total() => a.Scan(0, (x, y) => x + y).Concat(a.Aggregate((x, y) => x + y));
        }
        """,
        """
        rx.skip-to-take: a.Take(3).Skip(1) => a.Take(3).Take(1)
        rx.take-to-skip: a.Take(3) => a.Skip(3)
        rx.remove-take: a.Take(3) => a.AsObservable()
        rx.skip-while-to-take-while: a.TakeWhile(x => x > 0).SkipWhile(x => x < 5) => a.TakeWhile(x => x > 0).TakeWhile(x => x < 5)
        rx.take-while-to-skip-while: a.TakeWhile(x => x > 0) => a.SkipWhile(x => x > 0)
        rx.skip-until-to-take-until: a.TakeUntil(b).SkipUntil(b) => a.TakeUntil(b).TakeUntil(b)
        rx.take-until-to-skip-until: a.TakeUntil(b) => a.SkipUntil(b)
        rx.remove-take-until: a.TakeUntil(b) => a.AsObservable()
        rx.skip-last-to-take-last: a.TakeLast(2).SkipLast(1) => a.TakeLast(2).TakeLast(1)
        rx.take-last-to-skip-last: a.TakeLast(2) => a.SkipLast(2)
        rx.concat-to-merge: a.FirstAsync().Concat(a.LastOrDefaultAsync()) => a.FirstAsync().Merge(a.LastOrDefaultAsync())
        rx.first-to-last: a.FirstAsync() => a.LastAsync()
        rx.last-to-first: a.LastOrDefaultAsync() => a.FirstOrDefaultAsync()
        rx.concat-to-merge: a.Any(x => x > 1).Concat(a.All(x => x > 1)).Concat(a.Any()) => a.Any(x => x > 1).Concat(a.All(x => x > 1)).Merge(a.Any())
        rx.concat-to-merge: a.Any(x => x > 1).Concat(a.All(x => x > 1)) => a.Any(x => x > 1).Merge(a.All(x => x > 1))
        rx.any-to-all: a.Any(x => x > 1) => a.All(x => x > 1)
        rx.all-to-any: a.All(x => x > 1) => a.Any(x => x > 1)
        rx.concat-to-merge: a.Min().Concat(a.Max()) => a.Min().Merge(a.Max())
        rx.min-to-max: a.Min() => a.Max()
        rx.max-to-min: a.Max() => a.Min()
        rx.concat-to-merge: a.Scan(0, (x, y) => x + y).Concat(a.Aggregate((x, y) => x + y)) => a.Scan(0, (x, y) => x + y).Merge(a.Aggregate((x, y) => x + y))
        rx.scan-to-reduce: a.Scan(0, (x, y) => x + y) => a.Aggregate(0, (x, y) => x + y)
        rx.reduce-to-scan: a.Aggregate((x, y) => x + y) => a.Scan((x, y) => x + y)
        """);

    [Fact]
    public void Operators_that_can_be_left_out() => Rx(
        """
        public class Streams(IObservable<int> a, Subject<int> subject, IScheduler ui)
        {
            private static readonly TimeSpan s_wait = TimeSpan.FromSeconds(1);
            public IObservable<int> Filter() => a.Where(x => x > 0).DistinctUntilChanged().Distinct(x => x % 10);
            public IObservable<int> FromSubject() => subject.Where(x => x > 0);
            public IObservable<int> Times() => a.Throttle(s_wait, ui).Sample(s_wait).Delay(s_wait).Timeout(s_wait);
            public IObservable<int> Around() => a.StartWith(1).Append(2).DefaultIfEmpty(3);
            public IObservable<int> Errors() => a.Catch(a).Catch((InvalidOperationException e) => a).Retry(3).Repeat(2);
            public IObservable<int> Effects(Action<int> log) => a.Do(log).Finally(() => log(0));
            public IObservable<int> Shared() => a.Publish().RefCount().Replay(1).RefCount();
            public IConnectableObservable<int> Replayed() => a.Replay(1);
            public IObservable<int> Connectable() => a.Publish().Append(2);
            public IObservable<int> Threads() => a.ObserveOn(ui).SubscribeOn(ui);
            public IObservable<int> Static() => Observable.Catch(a, a);
        }
        """,
        """
        rx.remove-distinct: a.Where(x => x > 0).DistinctUntilChanged().Distinct(x => x % 10) => a.Where(x => x > 0).DistinctUntilChanged().AsObservable()
        rx.remove-distinct: a.Where(x => x > 0).DistinctUntilChanged() => a.Where(x => x > 0).AsObservable()
        rx.remove-filter: a.Where(x => x > 0) => a.AsObservable()
        rx.remove-filter: subject.Where(x => x > 0) => subject.AsObservable()
        rx.remove-timeout: a.Throttle(s_wait, ui).Sample(s_wait).Delay(s_wait).Timeout(s_wait) => a.Throttle(s_wait, ui).Sample(s_wait).Delay(s_wait).AsObservable()
        rx.remove-delay: a.Throttle(s_wait, ui).Sample(s_wait).Delay(s_wait) => a.Throttle(s_wait, ui).Sample(s_wait).AsObservable()
        rx.throttle-to-debounce: a.Throttle(s_wait, ui).Sample(s_wait) => a.Throttle(s_wait, ui).Throttle(s_wait)
        rx.remove-throttle: a.Throttle(s_wait, ui).Sample(s_wait) => a.Throttle(s_wait, ui).AsObservable()
        rx.debounce-to-throttle: a.Throttle(s_wait, ui) => a.Sample(s_wait, ui)
        rx.remove-debounce: a.Throttle(s_wait, ui) => a.AsObservable()
        rx.remove-default-if-empty: a.StartWith(1).Append(2).DefaultIfEmpty(3) => a.StartWith(1).Append(2).AsObservable()
        rx.remove-append: a.StartWith(1).Append(2) => a.StartWith(1).AsObservable()
        rx.remove-start-with: a.StartWith(1) => a.AsObservable()
        rx.remove-repeat: a.Catch(a).Catch((InvalidOperationException e) => a).Retry(3).Repeat(2) => a.Catch(a).Catch((InvalidOperationException e) => a).Retry(3).AsObservable()
        rx.remove-retry: a.Catch(a).Catch((InvalidOperationException e) => a).Retry(3) => a.Catch(a).Catch((InvalidOperationException e) => a).AsObservable()
        rx.remove-catch: a.Catch(a).Catch((InvalidOperationException e) => a) => a.Catch(a).AsObservable()
        rx.remove-catch: a.Catch(a) => a.AsObservable()
        rx.remove-finally: a.Do(log).Finally(() => log(0)) => a.Do(log).AsObservable()
        rx.remove-tap: a.Do(log) => a.AsObservable()
        rx.remove-share: a.Publish().RefCount().Replay(1).RefCount() => a.Publish().RefCount().AsObservable()
        rx.replay-to-publish: a.Publish().RefCount().Replay(1) => a.Publish().RefCount().Publish()
        rx.remove-share: a.Publish().RefCount() => a.AsObservable()
        rx.replay-to-publish: a.Replay(1) => a.Publish()
        rx.remove-append: a.Publish().Append(2) => a.Publish().AsObservable()
        rx.remove-scheduler: a.ObserveOn(ui).SubscribeOn(ui) => a.ObserveOn(ui).AsObservable()
        rx.remove-scheduler: a.ObserveOn(ui) => a.AsObservable()
        """,
        "rx.remove-scheduler");

    [Fact]
    public void Subscribers() => Rx(
        """
        using System.Reactive.Disposables;
        using System.Reactive.Disposables.Fluent;
        public class Listener(IObservable<int> a, CompositeDisposable all, Action<int> log)
        {
            public IDisposable OnlyValues() => a.Subscribe(log);
            public IDisposable Errors() => a.Subscribe(log, e => log(-1));
            public IDisposable End() => a.Subscribe(log, () => log(0));
            public IDisposable Everything() => a.Subscribe(log, onError: e => log(-1), onCompleted: () => log(0));
            public void Forever() { a.Subscribe(log).DisposeWith(all); }
            public void Later(IDisposable one) { one.DisposeWith(all); }
            public void Fail(IObserver<int> o, Subject<int> s, Exception e) { o.OnError(e); s.OnError(e); }
            public void Arrow(IObserver<int> o, Exception e) => o.OnError(e);
            public void Own(Sink o, Exception e) { o.OnError(e); }
            public IDisposable Pass(IObserver<int> o) => a.Subscribe(o.OnNext, e => o.OnError(e));
        }
        public class Sink : IDisposable, IObserver<int> { public void Dispose() { } public void OnNext(int value) { } public void OnError(Exception error) { } public void OnCompleted() { } }
        """,
        """
        rx.drop-error-handler: a.Subscribe(log, e => log(-1)) => a.Subscribe(log)
        rx.drop-completed-handler: a.Subscribe(log, () => log(0)) => a.Subscribe(log)
        rx.drop-error-handler: a.Subscribe(log, onError: e => log(-1), onCompleted: () => log(0)) => a.Subscribe(log, onCompleted: () => log(0))
        rx.drop-completed-handler: a.Subscribe(log, onError: e => log(-1), onCompleted: () => log(0)) => a.Subscribe(log, onError: e => log(-1))
        rx.leak-subscription: a.Subscribe(log).DisposeWith(all) => a.Subscribe(log)
        rx.error-to-completed: o.OnError(e) => o.OnCompleted()
        rx.error-to-completed: s.OnError(e) => s.OnCompleted()
        rx.error-to-completed: o.OnError(e) => o.OnCompleted()
        rx.drop-error-handler: a.Subscribe(o.OnNext, e => o.OnError(e)) => a.Subscribe(o.OnNext)
        """);

    [Fact]
    public void Lists_and_types_with_the_same_names_are_left_alone() => Rx(
        """
        public class Query { public Query Where(int x) => this; public Query Merge(Query q) => this; public Query AsObservable() => this; public void OnError(Exception e) { } public void OnCompleted() { } }
        public class Lists(System.Collections.Generic.List<int> a, Query q)
        {
            public System.Collections.Generic.IEnumerable<int> Some() => System.Linq.Enumerable.Where(a, x => x > 0);
            public Query Other() => q.Where(1).Merge(q);
            public void Fail(Exception e) { q.OnError(e); }
            public IDisposable Listen() => new Bus().Subscribe(1, e => { });
            public IObservable<int> Mine(IObservable<int> b) => b.Throttle(2).SelectMany(3);
        }
        public class Bus { public IDisposable Subscribe(int a, Action<Exception> onError) => null!; public IDisposable Subscribe(int a) => null!; }
        public static class Own { public static IObservable<int> Throttle(this IObservable<int> a, int n) => a; public static IObservable<int> Sample(this IObservable<int> a, int n) => a; public static IObservable<int> SelectMany(this IObservable<int> a, int n) => a; }
        """,
        "");

    [Fact]
    public void The_streams_of_R3() => MutantList.Check(
        """
        using System;
        using System.Collections.Generic;
        using System.Threading.Tasks;
        using R3;
        public class Streams(Observable<int> a, Observable<int> b, List<IDisposable> all)
        {
            private static readonly TimeSpan s_wait = TimeSpan.FromSeconds(1);
            public Observable<int> Values() => a.Where(x => x > 0).Debounce(s_wait).Take(3).Merge(b);
            public Observable<int> Latest() => a.CombineLatest(b, (x, y) => x + y);
            public Observable<int> Load() => a.SelectMany(x => b);
            public Observable<int> Shared() => a.Share();
            public Task<int> First() => a.FirstAsync();
            public void Listen(Action<int> log) { a.Subscribe(log, e => log(-1), r => log(0)).AddTo(all); }
            public void Fail(Subject<int> s, Exception e) { s.OnErrorResume(e); }
        }
        """,
        ["rx.", "reactiveui."],
        [],
        """
        rx.merge-to-concat: a.Where(x => x > 0).Debounce(s_wait).Take(3).Merge(b) => a.Where(x => x > 0).Debounce(s_wait).Take(3).Concat(b)
        rx.take-to-skip: a.Where(x => x > 0).Debounce(s_wait).Take(3) => a.Where(x => x > 0).Debounce(s_wait).Skip(3)
        rx.remove-take: a.Where(x => x > 0).Debounce(s_wait).Take(3) => a.Where(x => x > 0).Debounce(s_wait).AsObservable()
        rx.debounce-to-throttle: a.Where(x => x > 0).Debounce(s_wait) => a.Where(x => x > 0).ThrottleLast(s_wait)
        rx.remove-debounce: a.Where(x => x > 0).Debounce(s_wait) => a.Where(x => x > 0).AsObservable()
        rx.remove-filter: a.Where(x => x > 0) => a.AsObservable()
        rx.combine-latest-to-zip: a.CombineLatest(b, (x, y) => x + y) => a.Zip(b, (x, y) => x + y)
        rx.merge-to-switch: a.SelectMany(x => b) => a.Select(x => b).Switch()
        rx.remove-share: a.Share() => a.AsObservable()
        rx.first-to-last: a.FirstAsync() => a.LastAsync()
        rx.leak-subscription: a.Subscribe(log, e => log(-1), r => log(0)).AddTo(all) => a.Subscribe(log, e => log(-1), r => log(0))
        rx.drop-error-handler: a.Subscribe(log, e => log(-1), r => log(0)) => a.Subscribe(log, r => log(0))
        rx.drop-completed-handler: a.Subscribe(log, e => log(-1), r => log(0)) => a.Subscribe(log, e => log(-1))
        rx.error-to-completed: s.OnErrorResume(e) => s.OnCompleted()
        """,
        libraries: [typeof(R3.Observable)]);

    private static void Rx(string source, string expected, params string[] include) => MutantList.Check(
        """
        using System;
        using System.Reactive.Concurrency;
        using System.Reactive.Linq;
        using System.Reactive.Subjects;

        """ + source,
        ["rx.", "reactiveui."],
        include,
        expected,
        libraries: [typeof(System.Reactive.Linq.Observable)]);

    // The shapes of ReactiveUI, without the package.
    private const string ReactiveUI = """
        using System;
        using ReactiveUI;
        namespace ReactiveUI
        {
            public interface IReactiveObject;
            public interface IViewFor;
            public interface IReactiveBinding : IDisposable;
            public class PlainCommand;
            public class ReactiveCommand
            {
                public static PlainCommand Create(Func<int> execute) => new();
                public static ReactiveCommand Create(Func<int> execute, IObservable<bool> canExecute) => new();
                public static ReactiveCommand Create(Action execute, IObservable<bool>? canExecute = null, object? scheduler = null) => new();
                public static ReactiveCommand CreateFromList(params IObservable<bool>[] canExecute) => new();
            }
            public static class Extensions
            {
                public static T RaiseAndSetIfChanged<T>(this IReactiveObject o, ref T field, T value, string? name = null) => field = value;
                public static T RaiseAndSetIfChanged<T>(this IReactiveObject o, T value, string name) => value;
                public static T RaiseAndSetIfChanged<T>(this IReactiveObject o, T value, ref T field) => field = value;
                public static IObservable<T> WhenAnyValue<S, T>(this S o, Func<S, T> property) => null!;
                public static IDisposable SuppressChangeNotifications(this IReactiveObject o) => null!;
                public static IDisposable DelayChangeNotifications(this IReactiveObject o) => null!;
                public static IReactiveBinding Bind(this IViewFor view, object? model, Func<int> from, Func<int> to) => null!;
                public static IReactiveBinding Bind(this IViewFor view, object? model, Func<int> from, Func<int> to, Func<int, int> there, Func<int, int> back) => null!;
                public static IReactiveBinding Bind(this IViewFor view, object? model, string from, string to) => null!;
                public static IReactiveBinding OneWayBind(this IViewFor view, object? model, Func<int> from, Func<int> to, Func<int, int>? there = null) => null!;
            }
        }

        """;

    [Fact]
    public void View_models_and_commands_of_ReactiveUI() => MutantList.Check(
        ReactiveUI + """
        public class Model : IReactiveObject
        {
            private int _count;
            public int Count { get => _count; set => this.RaiseAndSetIfChanged(ref _count, value); }
            public int Set(int value) { this.RaiseAndSetIfChanged(ref _count, value); return this.RaiseAndSetIfChanged(ref _count, value + 1); }
            public int Unlike(int value) => this.RaiseAndSetIfChanged(value, "Count") + this.RaiseAndSetIfChanged(value, ref _count);
            public IObservable<int> Counts() => this.WhenAnyValue(m => m.Count);
            public void Quiet() { using (this.SuppressChangeNotifications()) using (this.DelayChangeNotifications()) _count = 1; }
            public ReactiveCommand Last(IObservable<bool> can) => ReactiveCommand.Create(() => { }, can);
            public ReactiveCommand Between(IObservable<bool> can, object scheduler) => ReactiveCommand.Create(() => { }, can, scheduler);
            public ReactiveCommand Named(IObservable<bool> can, object scheduler) => ReactiveCommand.Create(() => { }, scheduler: scheduler, canExecute: can);
            public ReactiveCommand Always() => ReactiveCommand.Create(() => { }, null);
            public ReactiveCommand Typed(IObservable<bool> can) => ReactiveCommand.Create(() => 1, can);
            public ReactiveCommand Without() => ReactiveCommand.Create(() => { });
            public Func<int> Other(Func<int>[] calls) { calls[0](); return Create(1); }
            private static Func<int> Create(int canExecute) => () => canExecute;
        }
        """,
        ["reactiveui."],
        [],
        """
        reactiveui.skip-notification: this.RaiseAndSetIfChanged(ref _count, value) => (_count = value)
        reactiveui.skip-notification: this.RaiseAndSetIfChanged(ref _count, value) => _count = value
        reactiveui.skip-notification: this.RaiseAndSetIfChanged(ref _count, value + 1) => (_count = value + 1)
        reactiveui.no-initial-value: this.WhenAnyValue(m => m.Count) => global::System.Reactive.Linq.Observable.Skip(this.WhenAnyValue(m => m.Count), 1)
        reactiveui.only-initial-value: this.WhenAnyValue(m => m.Count) => global::System.Reactive.Linq.Observable.Take(this.WhenAnyValue(m => m.Count), 1)
        reactiveui.remove-suppress: this.SuppressChangeNotifications() => global::System.Reactive.Disposables.Disposable.Empty
        reactiveui.remove-suppress: this.DelayChangeNotifications() => global::System.Reactive.Disposables.Disposable.Empty
        reactiveui.drop-can-execute: ReactiveCommand.Create(() => { }, can) => ReactiveCommand.Create(() => { })
        reactiveui.negate-can-execute: ReactiveCommand.Create(() => { }, can) => ReactiveCommand.Create(() => { }, global::System.Reactive.Linq.Observable.Select(can, static can => !can))
        reactiveui.drop-can-execute: ReactiveCommand.Create(() => { }, can, scheduler) => ReactiveCommand.Create(() => { }, null, scheduler)
        reactiveui.negate-can-execute: ReactiveCommand.Create(() => { }, can, scheduler) => ReactiveCommand.Create(() => { }, global::System.Reactive.Linq.Observable.Select(can, static can => !can), scheduler)
        reactiveui.drop-can-execute: ReactiveCommand.Create(() => { }, scheduler: scheduler, canExecute: can) => ReactiveCommand.Create(() => { }, scheduler: scheduler)
        reactiveui.negate-can-execute: ReactiveCommand.Create(() => { }, scheduler: scheduler, canExecute: can) => ReactiveCommand.Create(() => { }, scheduler: scheduler, canExecute: global::System.Reactive.Linq.Observable.Select(can, static can => !can))
        reactiveui.negate-can-execute: ReactiveCommand.Create(() => 1, can) => ReactiveCommand.Create(() => 1, global::System.Reactive.Linq.Observable.Select(can, static can => !can))
        """,
        libraries: [typeof(System.Reactive.Linq.Observable)]);

    [Fact]
    public void Two_way_bindings_of_ReactiveUI() => MutantList.Check(
        ReactiveUI + """
        public static class Lists { public static T DisposeWith<T>(this T one, System.Collections.Generic.List<IDisposable> all) where T : IDisposable => one; }
        public class View(object model, System.Collections.Generic.List<IDisposable> all) : IViewFor
        {
            private static int Zero() => 0;
            public void Alone() { this.Bind(model, () => 1, Zero); }
            public void Converted() { this.Bind(model, () => 1, Zero, a => a, b => b); }
            public void Chained() { this.Bind(model, () => 1, Zero).DisposeWith(all); }
            public void Handed(Action<IDisposable> d) { d(this.Bind(model, () => 1, Zero)); }
            public void Exact(Action<IReactiveBinding, int> d) { d(this.Bind(model, () => 1, Zero), 2); }
            public IDisposable Returned() => this.Bind(model, () => 1, Zero);
            public IDisposable Kept() { IDisposable one = this.Bind(model, () => 1, Zero); return one; }
            public void NoOther() { this.Bind(model, "a", "b"); }
            public void NotOurs(Other other) { other.Bind(1, 2, 3); }
        }
        public class Other { public void Bind(int a, int b, int c) { } }
        """,
        ["reactiveui."],
        [],
        """
        reactiveui.bind-to-one-way: this.Bind(model, () => 1, Zero) => this.OneWayBind(model, () => 1, Zero)
        reactiveui.bind-to-one-way: this.Bind(model, () => 1, Zero, a => a, b => b) => this.OneWayBind(model, () => 1, Zero, a => a)
        reactiveui.bind-to-one-way: this.Bind(model, () => 1, Zero).DisposeWith(all) => this.OneWayBind(model, () => 1, Zero).DisposeWith(all)
        reactiveui.bind-to-one-way: d(this.Bind(model, () => 1, Zero)) => d(this.OneWayBind(model, () => 1, Zero))
        reactiveui.bind-to-one-way: d(this.Bind(model, () => 1, Zero), 2) => d(this.OneWayBind(model, () => 1, Zero), 2)
        """,
        libraries: [typeof(System.Reactive.Linq.Observable)]);

    [Fact]
    public void Operators_written_as_an_extension_block() => MutantList.Check(
        """
        using System;
        using ReactiveUI.Primitives;
        namespace ReactiveUI.Primitives
        {
            public static class LinqExtensions
            {
                extension<T>(IObservable<T> source)
                {
                    public IObservable<T> Where(Func<T, bool> chosen) => source;
                    public IObservable<T> Take(int count) => source;
                    public IObservable<T> Skip(int count) => source;
                }
            }
        }
        public class Streams(IObservable<int> a) { public IObservable<int> Few() => a.Where(x => x != 0).Take(3); }
        """,
        ["rx."],
        [],
        """
        rx.take-to-skip: a.Where(x => x != 0).Take(3) => a.Where(x => x != 0).Skip(3)
        """);

    /// <summary>ReactiveUI's own streams, without System.Reactive.</summary>
    [Fact]
    public void ReactiveUI_on_its_own_primitives() => MutantList.Check(
        ReactiveUI + """
        namespace ReactiveUI { public static class Subscriptions { public static IDisposable Subscribe<T>(this IObservable<T> source, Action<T> onNext, Action<Exception>? onError = null) => null!; } }
        namespace ReactiveUI.Primitives.Disposables { public static class Scope { public static IDisposable Empty => null!; } }
        namespace ReactiveUI.Primitives
        {
            public static class LinqExtensions
            {
                public static IObservable<T> Take<T>(this IObservable<T> source, int count) => source;
                public static IObservable<T> Skip<T>(this IObservable<T> source, int count) => source;
            }
            public static class Held { public static IDisposable DisposeWith(this IDisposable one, object all) => one; }
        }
        namespace ReactiveUI.Primitives.Signals
        {
            public static class Signal
            {
                public static IObservable<T> Take<T>(IObservable<T> source, int count) => source;
                public static IObservable<T> Skip<T>(IObservable<T> source, int count) => source;
            }
        }
        public class Model : IReactiveObject
        {
            public int Count => 1;
            public IDisposable Handled(IObservable<int> source) => source.Subscribe(_ => { }, _ => { });
            public IObservable<int> Last(IObservable<int> source) => ReactiveUI.Primitives.Signals.Signal.Take(source, 1);
            public IObservable<int> Counts() => this.WhenAnyValue(m => m.Count);
            public IDisposable Quiet() => ReactiveUI.Primitives.Held.DisposeWith(this.SuppressChangeNotifications(), 1);
        }
        """,
        ["rx.", "reactiveui."],
        [],
        """
        rx.drop-error-handler: source.Subscribe(_ => { }, _ => { }) => source.Subscribe(_ => { })
        rx.take-to-skip: ReactiveUI.Primitives.Signals.Signal.Take(source, 1) => ReactiveUI.Primitives.Signals.Signal.Skip(source, 1)
        reactiveui.no-initial-value: this.WhenAnyValue(m => m.Count) => global::ReactiveUI.Primitives.LinqExtensions.Skip(this.WhenAnyValue(m => m.Count), 1)
        reactiveui.only-initial-value: this.WhenAnyValue(m => m.Count) => global::ReactiveUI.Primitives.LinqExtensions.Take(this.WhenAnyValue(m => m.Count), 1)
        reactiveui.remove-suppress: this.SuppressChangeNotifications() => global::ReactiveUI.Primitives.Disposables.Scope.Empty
        """);
}
