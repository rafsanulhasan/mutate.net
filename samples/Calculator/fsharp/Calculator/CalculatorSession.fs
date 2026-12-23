namespace Calculator

open System

/// One line of the history.
type HistoryEntry = { Expression: string; Result: float }

/// A calculator as its user sees it: expressions, variables, the last answer, a memory key and a history.
[<Sealed>]
type CalculatorSession() =
    let mutable variables = Map [ "pi", Math.PI; "e", Math.E; "ans", 0.0 ]
    let mutable history: HistoryEntry list = []
    let mutable memory = 0.0

    let isReserved name =
        name = "pi" || name = "e" || name = "ans"

    let remember entry =
        history <- history @ [ entry ]

        if history.Length > CalculatorSession.HistoryLimit then
            history <- List.tail history

    static member HistoryLimit = 20

    member _.Memory = memory

    member _.Answer = variables["ans"]

    member _.History = history

    /// Works out "1 + 2", or "x = 1 + 2", which also keeps the result as x.
    member _.Evaluate(expression: string) =
        let result =
            match Tokenizer.tokenize expression with
            | { Kind = TokenKind.Name; Text = name } :: { Text = "=" } :: value ->
                if isReserved name then
                    raise (CalculatorException $"'{name}' cannot be changed")

                let result = Parser(value, variables).Evaluate()
                variables <- Map.add name result variables
                result
            | tokens -> Parser(tokens, variables).Evaluate()

        variables <- Map.add "ans" result variables

        remember
            {
                Expression = expression.Trim()
                Result = result
            }

        result

    member this.MemoryAdd() = memory <- memory + this.Answer

    member this.MemorySubtract() = memory <- memory - this.Answer

    member _.MemoryClear() = memory <- 0.0

    /// Makes the memory the last answer.
    member _.MemoryRecall() =
        variables <- Map.add "ans" memory variables
        memory

    member _.ClearHistory() = history <- []
