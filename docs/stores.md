# Redux, Fluxor and other stores

A store keeps an application's state in one place. Actions go in, *reducers* make the next state from the last one, and *effects* do
the work around it, such as calling a server. The `store.*` mutators (after preview7, not on NuGet yet) break those rules in ways
the ordinary mutators do not: an action that does nothing, a member that keeps its old value, a state that is changed instead
of copied, a selector that forgets what it worked out.

| Language | Libraries | Mutators |
| --- | --- | ---: |
| [C#](#c-fluxor) | Fluxor | 7 |
| [F#](#f-fluxor-and-elmish) | Fluxor, Elmish | 7 |
| [JavaScript and TypeScript](#javascript-and-typescript) | Redux, Redux Toolkit, Reselect, React's `useReducer`, NgRx, redux-observable, redux-saga | 13 |
| [Rust](#rust-yew-and-yewdux) | Yew's `Reducible`, Yewdux | 1 |
| [Go](#go-bubble-tea) | Bubble Tea, versions 1 and 2 | 2 |

There is nothing to configure. The mutators look at types and imports, and do nothing in code without such a library.
The same change has the same id in every language. `--exclude-mutator store.*` turns them all off, and `--exclude-mutator store.reducer.*`
one part. The samples have a store in each of these languages: see [Try it](#try-it).

## What a survivor means

| Id | A survivor means |
| --- | --- |
| `store.reducer.ignore-action` | no test looks at the state after this action |
| `store.reducer.drop-update` | no test looks at this member after the action |
| `store.reducer.drop-state-spread` | no test checks that the rest of the state stays |
| `store.reducer.mutate-state` | no test checks that the old state is left alone. Components that compare the old and the new state would not draw again |
| `store.reducer.drop-case`, `store.reducer.drop-slice` | no test sends the action, or reads that part of the store |
| `store.effect.*` | no test sees what the effect does |
| `store.dispatch.skip`, `store.dispatch.twice` | no test checks that the action is sent, or that it is sent one time only |
| `store.middleware.*` | no test sends an action that the middleware should stop, or one that it should let through |
| `store.selector.no-memo` | no test checks that the same state gives the same object |

## C# (Fluxor)

| Id | Change |
| --- | --- |
| `store.reducer.ignore-action` | what a reducer returns → the state it was given |
| `store.reducer.drop-update` | `state with { Count = 1, Name = n }` → the same without one of the members |
| `store.dispatch.skip` | `() => dispatcher.Dispatch(action)` → `() => { }`. The statement `dispatcher.Dispatch(action);` is removed by `statement.remove-void-call` |
| `store.dispatch.twice` | `dispatcher.Dispatch(action);` two times. In the [`strong` profile](mutator-profiles.md) |
| `store.effect.ignore-action` | an effect that is one expression → `Task.CompletedTask`. A block is emptied by the ordinary mutators |
| `store.middleware.allow-action`, `store.middleware.block-action` | what `MayDispatchAction` returns → `true`, `false` |

Reducers are methods with `[ReducerMethod]`, `Reducer<TState, TAction>.Reduce` and `On<TAction>` handlers; effects are methods with
`[EffectMethod]` and `Effect<TAction>.HandleAsync`. In a reducer, `with.remove` leaves its place to `store.reducer.ignore-action`,
which is the same change and runs by default.

A reducer is a plain function, so a test without a store kills most of its mutants. Compare the whole state, not one member:

```csharp
[Fact]
public void A_failure_is_shown() =>
    Assert.Equal(s_state with { Error = "no", IsBusy = false }, Reducers.Failed(s_state, new FailedAction("no")));
```

`s_state` needs a value in every member that differs from the one the reducer sets. From a new state, `IsBusy = false` changes nothing,
and its mutant survives.

## F# (Fluxor and Elmish)

The mutators of C# but `store.dispatch.skip`, and one for Elmish:

| Id | Change |
| --- | --- |
| `store.effect.drop-command` | `model, Cmd.ofMsg Load` → `model, Cmd.none`, for any command |

In Elmish the reducer is the `update` function, `Msg -> Model -> Model * Cmd<Msg>` or, for `Program.mkSimple`, `Msg -> Model -> Model`: `store.reducer.ignore-action` and
`store.reducer.drop-update` change the model it returns, and leave its command.

## JavaScript and TypeScript

| Id | Change |
| --- | --- |
| `store.reducer.ignore-action` | what a reducer returns → `state` |
| `store.reducer.drop-update` | `{ ...state, a: 1, b: 2 }` → `{ ...state, b: 2 }` |
| `store.reducer.drop-state-spread` | `{ ...state, a: 1 }` → `{ a: 1 }`, `[...state.items, item]` → `[item]` |
| `store.reducer.mutate-state` | `{ ...state, a: 1 }` → `Object.assign(state, { a: 1 })`, `[...state, x]` → `(state.push(x), state)`. Not in files that use Redux Toolkit or Immer, where the state is a draft that may be changed |
| `store.reducer.drop-case` | remove `addCase`, `addMatcher`, `addAsyncThunk` or `addDefaultCase`; `on(a, b, reducer)` → `on(b, reducer)` in NgRx |
| `store.reducer.drop-slice` | remove a reducer from `combineReducers`, `configureStore`, `provideStore` or `StoreModule.forRoot` |
| `store.entity.other-operation` | entity adapters: `addOne` ↔ `upsertOne`, `addMany` ↔ `upsertMany`, `setOne` → `addOne`, `setMany` → `addMany`, `setAll` → `setMany` |
| `store.effect.ignore-action` | `ofType(a, b)` → `ofType(b)`, in NgRx and redux-observable |
| `store.effect.skip` | redux-saga: `yield put(action)`, `yield call(f)`, `yield takeEvery(...)`, ... → `yield undefined` |
| `store.effect.reject-to-fulfill` | in a thunk, `rejectWithValue(error)` → `error`: the failure arrives as a success |
| `store.dispatch.drop-unwrap` | `dispatch(thunk()).unwrap()` → `dispatch(thunk())`: a failure is no longer thrown |
| `store.middleware.block-action` | `return next(action)` → `return undefined` |
| `store.selector.no-memo` | a `createSelector` that builds an object or array builds a new one on every call |

A plain reducer is any function of two parameters whose second is named `action`, or takes `type` out of it: `(state, action) => ...`. Every
other mutator needs an `import` from the library. Both engines (Rust and Babel) find the same mutants.

A frozen state kills `store.reducer.mutate-state`, and so does a look at the old state after the action:

```ts
const before = Object.freeze({ digits: 3, grouped: false });
expect(displayReducer(before, { type: 'display/digits', digits: 5 })).toEqual({ digits: 5, grouped: false });
```

Ask a selector two times to kill `store.selector.no-memo`:

```ts
const list = selectHistory(store.getState());
expect(selectHistory({ ...store.getState() })).toBe(list);
```

Redux Toolkit runs `extraReducers: (builder) => ...` one time, when the reducer is first used, whichever test does that. The mutants in it are
[static](static-mutants.md): every test runs against each of them, and the store's code is loaded again for that run.

## Rust (Yew and Yewdux)

| Id | Change |
| --- | --- |
| `store.reducer.ignore-action` | `Reducible::reduce(self: Rc<Self>, action)` returns `self`; Yewdux's `Reducer::apply(self, state)` returns `state` |

## Go (Bubble Tea)

| Id | Change |
| --- | --- |
| `store.reducer.ignore-action` | a `case` of a switch over the message returns `m, nil` at once |
| `store.effect.drop-command` | a returned `tea.Cmd` → `nil` |

They work in `Update` methods and in functions such as `func updateList(msg tea.Msg, m model) (tea.Model, tea.Cmd)`.

## Try it

The Calculator sample has its state in a store in five languages, next to the calculator itself:

```sh
cd samples/Calculator/csharp           # or fsharp
dotnet mutate --project Calculator.Store -t Calculator.Store.Tests --mutator-profile all
cd samples/Calculator/typescript-store && npm ci && dotnet mutate
cd samples/Calculator/go-terminal && dotnet mutate
cd samples/Calculator/rust-store && dotnet mutate
```

One run of each on December 25, 2026, on Linux with 4 cores:

| Sample | Library | Mutants | Killed | `store.*` | Of them killed |
| --- | --- | ---: | ---: | ---: | ---: |
| `csharp/Calculator.Store` | Fluxor 6.11.0 | 52 | 49 | 18 | 17 |
| `fsharp/Calculator.Store` | Elmish 5.0.2 | 50 | 48 | 15 | 15 |
| `typescript-store` | Redux Toolkit 2.17.0 | 104 | 99 | 27 | 27 |
| `go-terminal` | Bubble Tea 1.3.11 | 18 | 17 | 10 | 9 |
| `rust-store` | Yew 0.23, Yewdux 0.13 | 11 | 10 | 2 | 2 |

The two that survive show real gaps. No C# test counts the actions, so `store.dispatch.twice` survives on the error an effect
reports. No Go test needs the space that a user types, because `2*3` is as good as `2 * 3`.

Small projects outside the repository were run in the same way with Fluxor in F#, Redux with redux-saga, redux-observable and Reselect, and Bubble Tea 2.0.
NgRx was tried only on source text: its mutants are found and placed, and no NgRx application was run.

## Limits

- Removing `[ReducerMethod]`, `[EffectMethod]` or `[FeatureState]` is not a mutant. Fluxor reads attributes from the compiled assembly, so each such
  mutant would need an assembly of its own.
- JavaScript: libraries are recognized by `import`, not by `require`. Plain reducers are found in either.
- JavaScript: `{ ...state, n: 1 }` → `{ n: 1 }` changes nothing when `n` is the only member of the state. No test kills that mutant.
- TypeScript: some mutants have a type error, such as a state without its other members. Tests run them all the same; with
  `--ts-checker` they become compile errors, which do not count ([typescript-checker.md](typescript-checker.md)).
- Zustand, Pinia, Vuex, MobX, TimeWarp.State and ReduxSimple have no mutators of their own. The ordinary mutators work in their code.
- Python, Java, PHP, C and C++ have none: no store library there has enough users.
- Stream operators around effects (`switchMap`, `mergeMap`, ...) are in a group of their own: [reactive.md](reactive.md).
