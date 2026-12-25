/// A store of each kind: an Elmish update function, and Fluxor's reducers, effects and middleware.
module Stores

open System.Threading.Tasks
open Elmish
open Fluxor

type Model = { Count: int; Step: int; Text: string }

type Msg =
    | Increment
    | Reset of int
    | Typed of string

let update msg model =
    match msg with
    | Increment -> { model with Count = model.Count + model.Step }, Cmd.none
    | Reset step ->
        { model with
            Count = 0
            Step = step },
        Cmd.ofMsg Increment
    | Typed text -> { model with Text = text }, Cmd.none

let elmish () =
    let model, command = update (Reset 5) { Count = 7; Step = 1; Text = "" }
    $"{model.Count} {model.Step} {command.Length}"

type Reducers() =
    [<ReducerMethod>]
    static member OnTyped(state: Model, text: string) = { state with Text = text; Count = text.Length }

type Effects() =
    [<EffectMethod>]
    member _.Load(text: string, dispatcher: IDispatcher) : Task =
        task { dispatcher.Dispatch(text) } :> Task

type OnlyText() =
    inherit Middleware()
    override _.MayDispatchAction(action) = action :? string

type Recorder() =
    member val Count = 0 with get, set

    interface IDispatcher with
        member this.Dispatch(_) = this.Count <- this.Count + 1

let send (dispatcher: IDispatcher) =
    dispatcher.Dispatch("a")
    dispatcher.Dispatch(1)

let fluxor () =
    let state = Reducers.OnTyped({ Count = 7; Step = 1; Text = "" }, "abc")
    let recorder = Recorder()
    Effects().Load("a", recorder).Wait()
    send recorder
    $"{state.Text} {state.Count} {recorder.Count} {OnlyText().MayDispatchAction(1)}"
