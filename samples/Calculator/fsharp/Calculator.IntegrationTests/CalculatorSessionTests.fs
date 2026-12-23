namespace Calculator.IntegrationTests

open Calculator
open Xunit

type CalculatorSessionTests() =
    let session = CalculatorSession()

    let evaluate expression = session.Evaluate expression |> ignore

    [<Fact>]
    member _.``Keeps the last answer``() =
        Assert.Equal(0.0, session.Answer)
        evaluate "6 * 7"
        Assert.Equal(42.0, session.Answer)
        Assert.Equal(43.0, session.Evaluate "ans + 1")

    [<Fact>]
    member _.``Keeps variables``() =
        Assert.Equal(6.0, session.Evaluate "x = 2 * 3")
        Assert.Equal(36.0, session.Evaluate "x ^ 2")
        Assert.Equal(7.0, session.Evaluate "x = x + 1")
        Assert.Equal(7.0, session.Evaluate "x")

    [<Theory>]
    [<InlineData("pi")>]
    [<InlineData("e")>]
    [<InlineData("ans")>]
    member _.``Constants cannot be changed``(name: string) =
        let error = Assert.Throws<CalculatorException>(fun () -> evaluate $"{name} = 1")

        Assert.Equal($"'{name}' cannot be changed", error.Message)

    [<Fact>]
    member _.``An assignment needs a name and a value``() =
        for expression in [ "1 = 2"; "x =" ] do
            Assert.Throws<CalculatorException>(fun () -> evaluate expression) |> ignore

    [<Fact>]
    member _.``The memory adds subtracts recalls and clears``() =
        evaluate "5"
        session.MemoryAdd()
        session.MemoryAdd()
        evaluate "3"
        session.MemorySubtract()
        Assert.Equal(7.0, session.Memory)
        Assert.Equal(7.0, session.MemoryRecall())
        Assert.Equal(7.0, session.Answer)
        session.MemoryClear()
        Assert.Equal(0.0, session.Memory)

    [<Fact>]
    member _.``Keeps a history``() =
        evaluate " 1 + 1 "
        evaluate "y = 5"

        Assert.Equal<HistoryEntry list>(
            [
                { Expression = "1 + 1"; Result = 2.0 }
                { Expression = "y = 5"; Result = 5.0 }
            ],
            session.History
        )

        session.ClearHistory()
        Assert.Empty session.History

    [<Fact>]
    member _.``The history drops its oldest line``() =
        for i in 1 .. CalculatorSession.HistoryLimit do
            evaluate $"{i}"

        Assert.Equal(20, session.History.Length)
        Assert.Equal(1.0, session.History[0].Result)
        evaluate "21"
        Assert.Equal(20, session.History.Length)
        Assert.Equal(2.0, session.History[0].Result)
        Assert.Equal(21.0, session.History[19].Result)
