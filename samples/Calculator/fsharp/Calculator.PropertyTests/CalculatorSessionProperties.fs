module Calculator.PropertyTests.CalculatorSessionProperties

open Calculator
open FsCheck.Xunit

[<Property>]
let ``The history holds the last lines in order`` (numbers: int list) =
    let session = CalculatorSession()
    let results = numbers |> List.map (fun number -> session.Evaluate $"{number}")
    let kept = min results.Length CalculatorSession.HistoryLimit
    (session.History |> List.map _.Result) = (results |> List.skip (results.Length - kept))

[<Property>]
let ``The memory is the sum of what was added less what was taken`` (steps: (int16 * bool) list) =
    let session = CalculatorSession()

    for number, adds in steps do
        session.Evaluate $"{number}" |> ignore

        if adds then
            session.MemoryAdd()
        else
            session.MemorySubtract()

    let expected =
        steps
        |> List.sumBy (fun (number, adds) -> if adds then float number else -(float number))

    session.Memory = expected
    && session.MemoryRecall() = expected
    && session.Answer = expected

[<Property>]
let ``A variable keeps its last value`` (first: int) (second: int) (other: int) =
    let session = CalculatorSession()

    for line in [ $"x = {first}"; $"y = {other}"; $"x = {second}" ] do
        session.Evaluate line |> ignore

    session.Evaluate "x" = float second
    && session.Evaluate "y" = float other
    && session.Evaluate "ans" = float other
