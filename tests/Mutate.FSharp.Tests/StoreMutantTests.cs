namespace MutateNet.FSharp.Tests;

/// <summary>The store.* mutants of Elmish update functions and Fluxor stores. Every/Stores.fs runs some of them.</summary>
public sealed class StoreMutantTests
{
    private const string Elmish = """
        namespace Elmish
        type Dispatch<'msg> = 'msg -> unit
        type Effect<'msg> = Dispatch<'msg> -> unit
        type Cmd<'msg> = Effect<'msg> list
        module Cmd =
            let none : Cmd<'msg> = []
            let ofMsg (msg: 'msg) : Cmd<'msg> = [ fun dispatch -> dispatch msg ]
        namespace App
        open Elmish
        type Model = { Count: int; Name: string }
        type Msg = Add of int | Clear | Other

        """;

    private const string Fluxor = """
        namespace Fluxor
        open System
        open System.Threading.Tasks
        type ReducerMethodAttribute() = inherit Attribute()
        type EffectMethodAttribute() = inherit Attribute()
        type IDispatcher = abstract Dispatch: action: obj -> unit
        [<AbstractClass>]
        type Reducer<'state, 'action>() = abstract Reduce: state: 'state * action: 'action -> 'state
        [<AbstractClass>]
        type Effect<'action>() = abstract HandleAsync: action: 'action * dispatcher: IDispatcher -> Task
        type Middleware() =
            abstract MayDispatchAction: action: obj -> bool
            default _.MayDispatchAction(_) = true
        namespace App
        open System.Threading.Tasks
        open Fluxor
        type State = { Count: int; Name: string }

        """;

    [Fact]
    public void An_update_function_ignores_a_message_keeps_a_field_and_drops_its_command() =>
        FSharpCode.HasMutants(
            Elmish + """
            module Program =
                let init () = { Count = 0; Name = "" }, Cmd.ofMsg Clear
                let other msg model = { model with Name = msg }, Cmd.none
                let update msg model =
                    match msg with
                    | Add n when n > 0 ->
                        let next = { model with Count = model.Count + n }
                        next, Cmd.ofMsg Clear
                    | Add _ -> model, []
                    | Clear -> { model with Count = 0; Name = model.Name }, Cmd.none
                    | Other -> other "x" model
                let pair (a: int) = a, [ 1 ]
            """,
            """
            store.effect.drop-command: Cmd.ofMsg Clear -> Cmd.none as []
            store.reducer.ignore-action: { model with Name = msg } -> model
            store.reducer.drop-update: model.Count + n -> model.Count
            store.reducer.ignore-action: next -> model
            store.effect.drop-command: Cmd.ofMsg Clear -> Cmd.none as []
            store.reducer.ignore-action: { model with Count = 0; Name = model.Name } -> model
            store.reducer.drop-update: 0 -> model.Count
            store.reducer.ignore-action: other "x" model -> model, Cmd.none as (model, [])
            """,
            "store.*");

    [Fact]
    public void An_update_function_without_commands() =>
        FSharpCode.HasMutants(
            Elmish + """
            module Program =
                let update msg model =
                    match msg with
                    | Add n -> { model with Count = n }
                    | _ -> model
                let updated msg model = if msg = Clear then { model with Count = 1 } else model
            """,
            "store.reducer.ignore-action: { model with Count = n } -> model",
            "store.*");

    [Fact]
    public void Removing_with_does_not_repeat_a_store_mutant() =>
        FSharpCode.HasMutants(
            Elmish + """
            module Program =
                let update msg model =
                    match msg with
                    | Add n -> { model with Count = n }
                    | _ -> let next = { model with Count = 1; Name = "" } in next
                let updated model = { model with Count = 1 }
            """,
            """
            with.remove: { model with Count = 1; Name = "" } -> model as (model)
            with.remove: { model with Count = 1 } -> model as (model)
            """,
            "with.*");

    [Fact]
    public void The_reducers_effects_and_middleware_of_Fluxor() =>
        FSharpCode.HasMutants(
            Fluxor + """
            type Reducers() =
                [<ReducerMethod>]
                static member Both(state: State, action: string) = { state with Count = 1; Name = action }
                [<Fluxor.ReducerMethodAttribute>]
                static member Sometimes(state: State, action: int) = if action > 0 then { state with Count = action } else state
                static member NotOne(state: State, action: int) = { state with Count = action }
                [<System.Obsolete("old"); ReducerMethod>]
                static member Helped(state: State, action: char) =
                    let helper (state: State) = { state with Count = 8; Name = "" }
                    helper state
            type ByClass() =
                inherit Reducer<State, int>()
                override _.Reduce(state, action) = { state with Count = action }
                member _.Reduce(state: State, action: string) = { state with Name = action }
                member _.Next(state: State, action: int) = { state with Count = action }
            type Effects() =
                [<EffectMethod>]
                member _.Load(action: int, dispatcher: IDispatcher) : Task = Task.Delay(action)
                [<EffectMethod>]
                member _.Nothing(action: string, dispatcher: IDispatcher) = Task.CompletedTask
                member _.NotOne(action: int) = Task.Delay(action)
            type LoadEffect() =
                inherit Effect<int>()
                override _.HandleAsync(action, dispatcher) = task { dispatcher.Dispatch(action) } :> Task
            type Gate() =
                inherit Middleware()
                override _.MayDispatchAction(action) = action :? int
            type Other() =
                member _.Dispatch(x: int) = ()
                member this.Go(dispatcher: IDispatcher) =
                    this.Dispatch(1)
                    dispatcher.Dispatch("a")
            """,
            """
            store.reducer.ignore-action: { state with Count = 1; Name = action } -> state
            store.reducer.drop-update: 1 -> state.Count
            store.reducer.drop-update: action -> state.Name
            store.reducer.ignore-action: { state with Count = action } -> state
            store.reducer.ignore-action: helper state -> state
            store.reducer.ignore-action: { state with Count = action } -> state
            store.effect.ignore-action: Task.Delay(action) -> Task.CompletedTask as System.Threading.Tasks.Task.CompletedTask
            store.effect.ignore-action: task { dispatcher.Dispatch(action) } :> Task -> Task.CompletedTask as System.Threading.Tasks.Task.CompletedTask
            store.middleware.allow-action: action :? int -> true
            store.middleware.block-action: action :? int -> false
            store.dispatch.twice: dispatcher.Dispatch("a") -> (dispatcher.Dispatch("a"); dispatcher.Dispatch("a"))
            """,
            "store.*");

    [Fact]
    public void Every_way_to_end_a_reducer() =>
        FSharpCode.HasMutants(
            Fluxor + """
            type Reducers() =
                [<ReducerMethod>]
                static member Typed(state: State, action: int) = ({ state with Count = 1 } : State)
                [<ReducerMethod>]
                static member After(state: State, action: string) =
                    printfn "%s" action
                    { state with Count = 2 }
                [<ReducerMethod>]
                static member Caught(state: State, action: bool) =
                    try { state with Count = 3 }
                    with
                    | :? System.ArgumentException -> { state with Count = 4 }
                    | _ -> state
                [<ReducerMethod>]
                static member Closed(state: State, action: char) =
                    try { state with Count = 5 }
                    finally printfn "done"
                [<ReducerMethod>]
                static member Taken(state: State, (a: int, b: int)) = { state with Count = 6 }
            """,
            """
            store.reducer.ignore-action: { state with Count = 1 } -> state
            store.reducer.ignore-action: { state with Count = 2 } -> state
            store.reducer.ignore-action: { state with Count = 3 } -> state
            store.reducer.ignore-action: { state with Count = 4 } -> state
            store.reducer.ignore-action: { state with Count = 5 } -> state
            """,
            "store.*");

    [Fact]
    public void A_function_written_as_a_lambda_has_no_parameters_of_its_own() =>
        FSharpCode.HasMutants(
            Elmish + """
            module Program =
                let init = fun () -> { Count = 0; Name = "" }, Cmd.ofMsg Clear
            """,
            "",
            "store.*");

    /// <summary>Functions that are nearly one of a store: another type, name, number of parameters or return value.</summary>
    [Fact]
    public void Functions_that_are_almost_part_of_a_store() =>
        FSharpCode.HasMutants(
            Fluxor + """
            type Reducers() =
                [<ReducerMethod>]
                static member OtherType(state: State, action: int) = action + 1
                [<ReducerMethod>]
                static member Unnamed((_: State), action: int) = { Count = action; Name = "" }
                [<ReducerMethod>]
                static member Nothing() = { Count = 1; Name = "" }
                [<ReducerMethod>]
                static member Thrown(state: State, action: int) : State = if action > 1 then failwith "no" else raise (System.Exception())
                [<ReducerMethod>]
                static member Nested(state: State, action: int) = (((if action > 0 then ({ state with Count = 7 }) else (state))))
            type Effects() =
                [<EffectMethod>]
                member _.Counted(action: int, dispatcher: IDispatcher) : Task<int> = Task.FromResult(action)
                [<EffectMethod>]
                member _.Unit(action: int, dispatcher: IDispatcher) = ()
                [<EffectMethod>]
                member _.Steps(action: int, dispatcher: IDispatcher) : Task =
                    dispatcher.Dispatch(action)
                    Task.Delay(action)
            type Gate() =
                inherit Middleware()
                override _.MayDispatchAction(action) = if action :? int then false else action :? string
            type Deep() =
                inherit Gate()
                override _.MayDispatchAction(action) = action :? char
            type Own() =
                member _.MayDispatchAction(action: obj) = action :? int
                member _.Reduce(state: State, action: int) = { state with Count = action }
                abstract HandleAsync: int -> Task
                default _.HandleAsync(action) = Task.Delay(action)
            type OwnChild() =
                inherit Own()
                override _.HandleAsync(action) = Task.Delay(action)
                override _.ToString() = "own"
            """,
            """
            store.reducer.ignore-action: { state with Count = 7 } -> state
            store.dispatch.twice: dispatcher.Dispatch(action) -> (dispatcher.Dispatch(action); dispatcher.Dispatch(action))
            store.middleware.allow-action: action :? string -> true
            store.middleware.block-action: action :? string -> false
            store.middleware.allow-action: action :? char -> true
            store.middleware.block-action: action :? char -> false
            """,
            "store.*");

    [Fact]
    public void Functions_that_are_almost_an_update_of_Elmish() =>
        FSharpCode.HasMutants(
            Elmish + """
            module Program =
                let struct' (msg: Msg) (model: Model) = struct (model, [ 1 ])
                let three (msg: Msg) (model: Model) = model, Cmd.ofMsg msg, 1
                let numbers (msg: Msg) (model: Model) = model, [ 1 ]
                let functions (msg: Msg) (model: Model) = model, [ fun (x: int) -> x ]
                let returning (msg: Msg) (model: Model) = model, [ fun (d: Msg -> int) -> () ]
                let answering (msg: Msg) (model: Model) = model, [ fun (d: Msg -> unit) -> 1 ]
                let unnamed (msg: Msg) ({ Count = n }: Model) = { Count = n + 1; Name = "" }, Cmd.ofMsg msg
                let failing (msg: Msg) (model: Model) : Model * Cmd<Msg> = failwith "no"
                let thrown (msg: Msg) (model: Model) : Model * Cmd<Msg> = failwith "no", Cmd.ofMsg msg
                let pair ((msg: Msg), (model: Model)) = { model with Name = "p" }, Cmd.ofMsg msg
                let other (msg: Msg) (model: Model) : Model * Cmd<Msg> = pair (msg, model)
                let two (before: Model) (after: Model) = { after with Count = before.Count }, Cmd.none
                let copied (msg: Msg) (model: Model) =
                    let old = model
                    { old with Count = 1; Name = "" }, Cmd.none
                let named (msg: Msg) (model: Model) = { model with Model.Count = 1; Name = "" }, Cmd.none
                let extended (msg: Msg) (model: Model) =
                    let next = { model with Count = 5 }
                    next, Cmd.none
                let bracketed (msg: Msg) (model: Model) = (model), Cmd.none
                let reset () : Model * Cmd<Msg> = { Count = 9; Name = "" }, Cmd.none
                let whatever _ (model: Model) : Model * Cmd<Msg> = { model with Count = 10 }, Cmd.none
            """,
            """
            store.effect.drop-command: Cmd.ofMsg msg -> Cmd.none as []
            store.effect.drop-command: Cmd.ofMsg msg -> Cmd.none as []
            store.reducer.ignore-action: { model with Name = "p" } -> model
            store.effect.drop-command: Cmd.ofMsg msg -> Cmd.none as []
            store.reducer.ignore-action: pair (msg, model) -> model, Cmd.none as (model, [])
            store.reducer.ignore-action: { after with Count = before.Count } -> after
            store.reducer.ignore-action: { old with Count = 1; Name = "" } -> model
            store.reducer.ignore-action: { model with Model.Count = 1; Name = "" } -> model
            store.reducer.drop-update: "" -> model.Name
            store.reducer.drop-update: 5 -> model.Count
            store.reducer.ignore-action: next -> model
            store.reducer.ignore-action: { model with Count = 10 } -> model
            """,
            "store.*");

    /// <summary>Only an update that takes a message and the model, in a file that uses Elmish.</summary>
    [Theory]
    [InlineData("let update (msg: int) (model: Model) = { model with Count = msg }", "Elmish", true)]
    [InlineData("let update (msg: int) (model: Model) = { model with Count = msg }", "Elmisj", false)]
    [InlineData("let upside (msg: int) (model: Model) = { model with Count = msg }", "Elmish", false)]
    [InlineData("let update (model: Model) = { model with Count = 1 }", "Elmish", false)]
    [InlineData("let update (a: int) (msg: int) (model: Model) = { model with Count = msg }", "Elmish", false)]
    [InlineData("let update (model: Model) (msg: int) = { model with Count = msg }", "Elmish", false)]
    [InlineData("let update (msg: int) (model: Model) = msg", "Elmish", false)]
    [InlineData("let update (msg: int) ({ Count = n }: Model) = { Count = n; Name = \"\" }", "Elmish", false)]
    public void An_update_without_commands_is_known_by_its_name_and_its_parameters(string function, string library, bool found) =>
        FSharpCode.Find($"module App // {library}\ntype Model = {{ Count: int; Name: string }}\n{function}\n", id => id.StartsWith("store.", StringComparison.Ordinal), typed: true)
            .Count.ShouldBe(found ? 1 : 0);

    /// <summary>Dispatched on the store itself or by an action over several lines, which cannot be written twice.</summary>
    [Fact]
    public void Dispatching() =>
        FSharpCode.HasMutants(
            """
            namespace Fluxor
            type IDispatcher = abstract Dispatch: action: obj -> unit
            type Dispatcher() =
                member _.Dispatch(action: obj) = ()
            type IStore =
                inherit IDispatcher
            type Own() = member _.Dispatch(action: obj) = ()
            namespace App
            open Fluxor
            module M =
                let run (d: Dispatcher) (i: IDispatcher) (s: IStore) (o: Own) =
                    d.Dispatch("a")
                    i.Dispatch 1
                    s.Dispatch("b")
                    o.Dispatch("c")
                    d.Dispatch(
                        "d")
            """,
            """
            store.dispatch.twice: d.Dispatch("a") -> (d.Dispatch("a"); d.Dispatch("a"))
            store.dispatch.twice: i.Dispatch 1 -> (i.Dispatch 1; i.Dispatch 1)
            store.dispatch.twice: s.Dispatch("b") -> (s.Dispatch("b"); s.Dispatch("b"))
            """,
            "store.*");
}
