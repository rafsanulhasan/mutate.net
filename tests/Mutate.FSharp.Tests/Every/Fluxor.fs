/// The shapes of Fluxor and Elmish that the store.* mutators look for, without the packages.
namespace Fluxor

open System
open System.Threading.Tasks

[<AttributeUsage(AttributeTargets.Method)>]
type ReducerMethodAttribute() =
    inherit Attribute()

[<AttributeUsage(AttributeTargets.Method)>]
type EffectMethodAttribute() =
    inherit Attribute()

type IDispatcher =
    abstract Dispatch: action: obj -> unit

[<AbstractClass>]
type Reducer<'state, 'action>() =
    abstract Reduce: state: 'state * action: 'action -> 'state

[<AbstractClass>]
type Effect<'action>() =
    abstract HandleAsync: action: 'action * dispatcher: IDispatcher -> Task

type Middleware() =
    abstract MayDispatchAction: action: obj -> bool
    default _.MayDispatchAction(_) = true

namespace Elmish

type Dispatch<'msg> = 'msg -> unit
type Effect<'msg> = Dispatch<'msg> -> unit
type Cmd<'msg> = Effect<'msg> list

[<RequireQualifiedAccess>]
module Cmd =
    let none<'msg> : Cmd<'msg> = List.empty
    let ofMsg (msg: 'msg) : Cmd<'msg> = [ fun dispatch -> dispatch msg ]
