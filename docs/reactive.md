# Rx.NET, RxJS, ReactiveUI and other reactive libraries

A stream (an *observable*) sends values over time, and *operators* combine, select, delay and repair them. The `rx.*` mutators (new in
preview8) change what an operator does to the stream: the older inner stream goes on, an error is no longer caught, values are not held back until a pause. The `reactiveui.*` mutators break view models of ReactiveUI: a property that changes
without telling anyone, a command that can run when it should not.

| Language | Libraries | Mutators |
| --- | --- | ---: |
| [C#](#c-and-f) | System.Reactive (Rx.NET), R3, ReactiveUI | 49, and 7 for ReactiveUI |
| [F#](#c-and-f) | System.Reactive, FSharp.Control.Reactive | 49 |
| [JavaScript and TypeScript](#javascript-and-typescript) | RxJS, Angular's `takeUntilDestroyed` | 45 |
| [Python](#python) | RxPY (`reactivex`, and `rx` before version 4) | 44 |
| [Java](#java) | RxJava, Reactor | 42 |
| [PHP](#php) | RxPHP | 36 |
| [Go](#go) | RxGo 2, samber/ro | 36 |
| [Rust](#rust) | rxrust, the `StreamExt` of futures and tokio-stream | 13 |

There is nothing to configure. The mutators look at types or imports, and do nothing in code without such a library.
The same change has the same id in every language. `--exclude-mutator rx.*` and `--exclude-mutator reactiveui.*` turn them off.
[mutators.md](mutators.md) lists every id for each language.

## What a survivor means

| Id | Change | A survivor means |
| --- | --- | --- |
| `rx.combine-latest-to-zip`, `rx.zip-to-combine-latest` | how two streams are paired | in every test both streams send in turn |
| `rx.merge-to-concat`, `rx.concat-to-merge` | side by side or one after the other | no test has two streams that send in the same time |
| `rx.switch-to-merge`, `rx.merge-to-switch`, `rx.exhaust-to-merge` | which inner streams go on | no test starts a second one while the first still runs |
| `rx.debounce-to-throttle`, `rx.throttle-to-debounce`, `rx.remove-debounce`, `rx.remove-throttle`, `rx.remove-delay`, `rx.remove-timeout` | time | no test moves the clock, or sends values fast enough |
| `rx.take-*`, `rx.skip-*`, `rx.first-to-last`, `rx.last-to-first`, `rx.remove-take`, `rx.remove-filter`, `rx.remove-distinct` | which values pass | no test sends a value that should be stopped |
| `rx.remove-take-until` | nothing ends the stream | no test checks that the stream stops: often a memory leak |
| `rx.remove-catch`, `rx.remove-retry`, `rx.drop-error-handler`, `rx.error-to-completed` | errors | no test makes the source fail |
| `rx.replay-to-publish`, `rx.remove-share` | what a second subscriber gets | no test subscribes twice or late |
| `rx.remove-start-with`, `rx.remove-append`, `rx.remove-default-if-empty` | values that are added | no test looks at the first or last value, or at an empty stream |
| `rx.remove-tap`, `rx.remove-finally`, `rx.drop-completed-handler` | side effects | no test looks at them |
| `rx.leak-subscription` | a subscription that is never disposed (C#, F#) | no test sends a value after the disposal |

## C# and F#

The operators are recognized by type, whether they are called as `xs.Take(3)`, `Observable.Take(xs, 3)` or, in F#, `Observable.take 3`.
Swaps are made only where the result has the same type, so no mutant breaks the build.

| Id | Change |
| --- | --- |
| `rx.switch-to-merge` | `Switch()` → `Merge()` |
| `rx.merge-to-switch` | `Merge()` → `Switch()`, `SelectMany(f)` → `Select(f).Switch()` |
| `rx.debounce-to-throttle` | Rx.NET's `Throttle(t)`, which waits for a pause, → `Sample(t)`; R3's `Debounce(t)` → `ThrottleLast(t)` |
| `rx.remove-share` | `Publish().RefCount()`, `Replay().RefCount()` and `Share()` are left out |
| `rx.leak-subscription` | `subscription.DisposeWith(disposables)` → `subscription` |
| `rx.remove-scheduler` | `ObserveOn(s)`, `SubscribeOn(s)` and `Synchronize()` are left out. In the [`strong` profile](mutator-profiles.md): most tests run on one thread, where this changes nothing |

### ReactiveUI (C#)

They work with ReactiveUI up to 23, which is built on System.Reactive, and with 24 and later, which has operators of its own.

| Id | Change | A survivor means |
| --- | --- | --- |
| `reactiveui.skip-notification` | `this.RaiseAndSetIfChanged(ref field, value)` → `field = value` | no test listens to the property |
| `reactiveui.no-initial-value` | `WhenAnyValue(...)` → `WhenAnyValue(...).Skip(1)` | no test looks at the state before the first change |
| `reactiveui.only-initial-value` | `WhenAnyValue(...)` → `WhenAnyValue(...).Take(1)` | no test changes the property afterwards |
| `reactiveui.drop-can-execute` | `ReactiveCommand.Create(run, canExecute)` → `ReactiveCommand.Create(run)` | no test looks at a command that must not run |
| `reactiveui.negate-can-execute` | `canExecute` → its opposite | no test looks at whether the command can run |
| `reactiveui.remove-suppress` | `SuppressChangeNotifications()`, `DelayChangeNotifications()` → nothing is held back | no test counts the notifications |
| `reactiveui.bind-to-one-way` | `this.Bind(...)` → `this.OneWayBind(...)` | no test types something into the view |

ReactiveUI 28 replaces `WhenAnyValue` and `Bind` at compile time, with C# interceptors that name a call by its place in the file. mutate.net
moves these along with the code, so other source generators with interceptors work now too.

## JavaScript and TypeScript

| Id | Change |
| --- | --- |
| `rx.switch-to-merge` | `switchMap(f)` → `mergeMap(f)` |
| `rx.merge-to-switch`, `rx.merge-to-concat` | `mergeMap(f)` → `switchMap(f)`, `concatMap(f)` |
| `rx.exhaust-to-merge` | `exhaustMap(f)` → `mergeMap(f)` |
| `rx.debounce-to-throttle` | `debounceTime(t)` → `throttleTime(t)` |
| `rx.remove-take-until` | `takeUntil(other)` and Angular's `takeUntilDestroyed()` → `source => source` |
| `rx.replay-to-publish` | `shareReplay()` → `share()` |
| `rx.drop-error-handler` | `subscribe({ next, error })` → `subscribe({ next })` |

An operator that is left out becomes `source => source`, so the rest of the `pipe` stays. Operators are found by `import` or `require` of
`rxjs`, `rxjs/operators` and `@angular/core/rxjs-interop`.

### JavaScript engines

mutate.net has two mutators for JavaScript, one in Rust and one with Babel, and both make the same mutants. The code they make has to do the same on
every JavaScript engine. `js/test/rxjs-engines.mjs` runs 79 mutants from both on an engine and compares each stream with Node's.
On December 25, 2026:

| Engine | Where it is used | Version | Result |
| --- | --- | --- | --- |
| V8 | Node | 22.24 | the reference: each of the 79 mutants changes its stream |
| V8 | Chromium | 159 | same |
| V8 | Deno | 2.9.10 | same |
| JavaScriptCore | Bun | 1.4.5 | same |
| JavaScriptCore | WebKitGTK, by its `jsc` | 2.52.6 | same |
| SpiderMonkey | GJS (GNOME) | 1.80.2, SpiderMonkey 115 | same |
| Hermes | React Native | 0.12 | same, as ES5 |
| QuickJS | embedded | 2021-03-27 | same |
| Boa | embedded in Rust | 0.22 | same |
| goja | embedded in Go, such as k6 | of December 24, 2026 | same, also as ES5 |
| GraalJS | Java | 25.6.5.1 | same |
| Rhino | Java | 1.9.3 | same as ES5; it cannot read the ES2020 script |
| Nashorn | Java | 15.7 | same, as ES5 |
| Jint | .NET | 4.18.2 | same |
| Duktape | embedded | 2.7 | same, as ES5 |
| MuJS | embedded | 1.3.3 | same, as ES5 |
| engine262 | the language standard, written as a program | December 2026 | same, but one run takes minutes |
| NiL.JS | .NET | 2.6.1725 | **differs**: RxJS's `timeout` fails with a `TypeError`, in code without mutants too. It cannot read the ES2020 script |

"As ES5" means that TypeScript translated the script first, for an engine without classes or arrow functions.

Not checked, because they could not be had on the test machine: the Firefox and Safari browsers themselves (their engines were, through
GJS, WebKitGTK and Bun), the newer Hermes that ships with React Native for phones only, Moddable XS and JerryScript.
mutate.net itself runs JavaScript tests on [the runtimes listed here](javascript-test-runners.md).

## Python

| Id | Change |
| --- | --- |
| `rx.switch-to-merge` | `ops.flat_map_latest(f)` → `ops.flat_map(f)` |
| `rx.debounce-to-throttle` | `ops.debounce(t)` → `ops.throttle_first(t)` |
| `rx.remove-filter` | `ops.filter(p)` is left out of the `pipe` |

The handlers of `subscribe` have no `rx.*` id: the ordinary `call.*` mutators take each argument away.

## Java

| Id | Change |
| --- | --- |
| `rx.switch-to-merge` | `switchMap(f)` → `flatMap(f)` |
| `rx.first-to-last` | `first(x)` → `last(x)`, `blockFirst()` → `blockLast()` |
| `rx.remove-catch` | `onErrorReturn(f)`, `onErrorResume(f)` and the like are left out |
| `rx.remove-tap` | `doOnNext(f)`, `doOnError(f)` and the like are left out |

The Java engine has no types. In a file that imports RxJava or Reactor, a method with the name of an operator counts as one, so a few
mutants do not compile, such as `concatMap` on a `Mono`. They are reported as compile errors and do not count.

## PHP

As for Java, with RxPHP's names: `flatMapLatest($f)` → `flatMap($f)`, `throttle($t)` left out, `$observer->onError($e)` → `$observer->onCompleted()`.
A file has to use the `Rx` namespace.

## Go

| Id | Change |
| --- | --- |
| `rx.merge-to-concat` | `rxgo.Merge(...)` → `rxgo.Concat(...)`, `ro.Merge(a, b)` → `ro.Concat(a, b)` |
| `rx.combine-latest-to-zip` | `ro.CombineLatest2(a, b)` → `ro.Zip2(a, b)` |
| `rx.remove-filter` | `.Filter(p)` left out in RxGo, `ro.Filter(p)` left out of the `ro.Pipe` |

Operators are recognized by type, with the variants of ro (`FilterI`, `FilterWithContext`).

## Rust

Every operator there has a type of its own, so one cannot take another's place. These mutants change what the operator is given:
`take(n)` → `take(usize::MAX)`, `skip(n)` → `skip(0)`, `filter(p)` lets everything through, `debounce(t)` waits for nothing.

## Tests that kill them

The Bank's Angular app asks for a loan offer and turns a failed request into an outcome of its own
([loan-api.ts](../samples/Bank/csharp/web/lending/src/app/loan-api.ts)):

```ts
.pipe(
  map((offer): QuoteOutcome => ({ status: 'offered', offer })),
  catchError((error: HttpErrorResponse) => of<QuoteOutcome>({ status: 'refused', problems: problemsOf(error) })),
);
```

A test that lets the request fail kills the mutant without `catchError` ([loan-api.spec.ts](../samples/Bank/csharp/web/lending/src/app/loan-api.spec.ts)):

```ts
backend.expectOne('/api/loans/car/quote').error(new ProgressEvent('error'));
...
expect(seen).toEqual([{ status: 'refused', problems: [{ code: 'api.unreachable', message }] }]);
```

Time is the hard part. The three projects of this repository have no streams that wait, so the next two tests stand on their own. Most of these libraries have a clock for tests that moves only when the test says so, and with it a test of a
one-second pause takes no second. In C#, with `Microsoft.Reactive.Testing`:

```csharp
[Fact]
public void Only_the_last_key_searches()
{
    var clock = new TestScheduler();
    var keys = new Subject<string>();
    var searches = new List<string>();
    using IDisposable subscription = keys.Throttle(TimeSpan.FromSeconds(1), clock).Subscribe(searches.Add);

    keys.OnNext("m");
    clock.AdvanceBy(TimeSpan.FromMilliseconds(900).Ticks);
    keys.OnNext("mu");
    clock.AdvanceBy(TimeSpan.FromMilliseconds(900).Ticks);
    Assert.Empty(searches);                                  // kills rx.remove-debounce and rx.debounce-to-throttle
    clock.AdvanceBy(TimeSpan.FromMilliseconds(100).Ticks);

    Assert.Equal(["mu"], searches);
}
```

The same clock is `TestScheduler` in RxJS (`rxjs/testing`), RxPY, RxJava and RxPHP, and `StepVerifier.withVirtualTime` in Reactor.
Code under test has to take its scheduler as a parameter, or no test can move its time.

To kill `rx.switch-to-merge`, let the older inner stream answer after the newer one has started:

```ts
const answers = { car: new Subject<string>(), mortgage: new Subject<string>() };
const seen: string[] = [];
from(['car', 'mortgage'] as const).pipe(switchMap((kind) => answers[kind])).subscribe((offer) => seen.push(offer));
answers.car.next('the old offer');
answers.mortgage.next('the new offer');
expect(seen).toEqual(['the new offer']);
```

## Tried on

One run of each on December 25, 2026, on Linux with 4 cores. Small projects written for the purpose, except the Bank sample.

| Project | Libraries | `rx.*` and `reactiveui.*` mutants | Killed |
| --- | --- | ---: | ---: |
| `samples/Bank/csharp/web/lending` (Angular) | RxJS 7.8.2 | 2 | 1 |
| Python | reactivex 6.1.2 | 28 | 27 |
| Java | RxJava 3.1.12, Reactor 3.8.1 | 78 | 74 |
| Go | RxGo 2.5.0, ro 0.4.1 | 22 | 20 |
| Rust | rxrust 1.0.0-rc.6, futures 0.3 | 22 | 21 |

- The survivor in the Bank is a real gap: no test destroys the quote form and checks that it stops listening (`takeUntilDestroyed()`).
- In Go, `rx.concat-to-merge` survives where the streams send everything at once: then both do the same.
- C# is tested on a view model with ReactiveUI 28.1.0 and 23.2.28 in `tests/fixtures/Reactive`, where 2 mutants survive, both listed in the test.
  mutate.net's own tests also compile its mutants of System.Reactive 7.0.0, R3 1.3.1 and FSharp.Control.Reactive 6.1.2.
- **RxPHP was not run.** Its mutants are found and placed in source text only.

## Limits

- JavaScript: operators that a project exports again from a file of its own are not recognized.
- Java, PHP, Python and Rust go by the imports of the file, not by types.
- C# query syntax over observables (`from x in xs where ...`) has no `rx.*`, only calls have.
- C and C++ have none: RxCpp is no longer maintained.
- ReactiveUI's `[Reactive]` and `[ObservableAsProperty]` attributes are not mutated.
- F# has no `reactiveui.*`.
- A mutant that never ends a stream can make a test wait. It then ends at the [time limit](loop-detection.md), and counts as killed once a second look confirms it.
