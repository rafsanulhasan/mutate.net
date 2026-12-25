/// The calculator as an Elmish program: a model, messages, and an update that gives the next model and a command.
module Calculator.Store.CalculatorPage

open System
open Calculator
open Elmish

let historyLimit = 20

/// What a calculator shows: the last answer, the memory key, the history and the last error.
type Model =
    {
        Answer: float
        Memory: float
        History: HistoryEntry list
        Error: string option
        /// True from the question to its answer.
        IsBusy: bool
    }

type Msg =
    | Evaluate of expression: string
    | Evaluated of HistoryEntry
    | Failed of message: string
    | MemoryAdd
    | MemoryClear
    | MemoryRecall
    | ClearHistory

let init () : Model * Cmd<Msg> =
    {
        Answer = 0.0
        Memory = 0.0
        History = []
        Error = None
        IsBusy = false
    },
    Cmd.none

let private work (answer: float) (expression: string) =
    let variables = Map [ "pi", Math.PI; "e", Math.E; "ans", answer ]

    {
        Expression = expression.Trim()
        Result = Parser(Tokenizer.tokenize expression, variables).Evaluate()
    }

let update (msg: Msg) (model: Model) : Model * Cmd<Msg> =
    match msg with
    | Evaluate expression ->
        { model with
            IsBusy = true
            Error = None
        },
        Cmd.OfFunc.either (work model.Answer) expression Evaluated (fun e -> Failed e.Message)
    | Evaluated entry ->
        let history = model.History @ [ entry ]

        { model with
            IsBusy = false
            Answer = entry.Result
            History =
                if history.Length > historyLimit then
                    List.tail history
                else
                    history
        },
        Cmd.none
    | Failed message ->
        { model with
            IsBusy = false
            Error = Some message
        },
        Cmd.none
    | MemoryAdd ->
        { model with
            Memory = model.Memory + model.Answer
        },
        Cmd.none
    | MemoryClear -> { model with Memory = 0.0 }, Cmd.none
    | MemoryRecall -> { model with Answer = model.Memory }, Cmd.none
    | ClearHistory -> { model with History = [] }, Cmd.none
