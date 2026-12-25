module Calculator.Store.Tests.CalculatorPageTests

open System
open Calculator
open Calculator.Store.CalculatorPage
open Xunit

let private entry expression result =
    {
        Expression = expression
        Result = result
    }

let private model =
    {
        Answer = 4.0
        Memory = 10.0
        History = [ entry "2 + 2" 4.0 ]
        Error = Some "earlier"
        IsBusy = true
    }

/// The next model alone.
let private next msg model = fst (update msg model)

/// Runs a message and everything its commands send, like the Elmish loop does.
let rec private run model msg =
    let model, commands = update msg model
    let sent = ResizeArray()
    commands |> List.iter (fun command -> command sent.Add)
    Seq.fold run model sent

[<Fact>]
let ``it starts empty`` () =
    let start, commands = init ()

    Assert.Equal(
        {
            Answer = 0.0
            Memory = 0.0
            History = []
            Error = None
            IsBusy = false
        },
        start
    )

    Assert.Empty commands

[<Fact>]
let ``a question makes it busy and clears the error`` () =
    Assert.Equal({ model with Error = None }, next (Evaluate "1") { model with IsBusy = false })

[<Fact>]
let ``an answer is shown and remembered`` () =
    let expected =
        { model with
            Answer = 9.0
            IsBusy = false
            History = [ entry "2 + 2" 4.0; entry "3 * 3" 9.0 ]
        }

    Assert.Equal(expected, next (Evaluated(entry "3 * 3" 9.0)) model)

[<Fact>]
let ``the oldest line leaves a full history`` () =
    let full = [ for i in 1..historyLimit -> entry $"{i}" (float i) ]
    let after = next (Evaluated(entry "21" 21.0)) { model with History = full }
    Assert.Equal<HistoryEntry list>(List.tail full @ [ entry "21" 21.0 ], after.History)

[<Fact>]
let ``a failure is shown`` () =
    Assert.Equal(
        { model with
            Error = Some "no"
            IsBusy = false
        },
        next (Failed "no") model
    )

[<Fact>]
let ``the memory adds, clears and recalls`` () =
    Assert.Equal({ model with Memory = 14.0 }, next MemoryAdd model)
    Assert.Equal({ model with Memory = 0.0 }, next MemoryClear model)
    Assert.Equal({ model with Answer = 10.0 }, next MemoryRecall model)

[<Fact>]
let ``the history is cleared`` () =
    Assert.Equal({ model with History = [] }, next ClearHistory model)

[<Fact>]
let ``a question is answered`` () =
    let after = run (run (fst (init ())) (Evaluate " 2 * pi ")) (Evaluate "ans / 2 + e")
    Assert.Equal(Math.PI + Math.E, after.Answer, 12)
    Assert.Equal<string list>([ "2 * pi"; "ans / 2 + e" ], after.History |> List.map _.Expression)
    Assert.False after.IsBusy

[<Fact>]
let ``a mistake is reported and leaves the answer`` () =
    let after = run model (Evaluate "1 / 0")
    Assert.Equal(4.0, after.Answer)
    Assert.True(after.Error.IsSome && after.Error <> Some "earlier")
    Assert.False after.IsBusy
