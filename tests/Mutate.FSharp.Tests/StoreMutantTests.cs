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
            type ByClass() =
                inherit Reducer<State, int>()
                override _.Reduce(state, action) = { state with Count = action }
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
}
