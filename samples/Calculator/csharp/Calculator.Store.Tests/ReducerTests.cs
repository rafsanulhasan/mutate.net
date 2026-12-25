using System.Collections.Immutable;

namespace Calculator.Store.Tests;

/// <summary>Reducers are plain functions: a state and an action in, the next state out.</summary>
public sealed class ReducerTests
{
    private static readonly CalculatorState s_state = new()
    {
        Answer = 4,
        Memory = 10,
        History = [new HistoryEntry("2 + 2", 4)],
        Error = "earlier",
        IsBusy = true,
    };

    [Fact]
    public void A_question_makes_it_busy_and_clears_the_error() =>
        Assert.Equal(s_state with { Error = null }, Reducers.Evaluate(s_state with { IsBusy = false }));

    [Fact]
    public void An_answer_is_shown_and_remembered()
    {
        CalculatorState next = Reducers.Evaluated(s_state, new EvaluatedAction(" 3 * 3 ", 9));

        Assert.Equal(s_state with { Answer = 9, IsBusy = false, History = next.History }, next);
        Assert.Equal([new HistoryEntry("2 + 2", 4), new HistoryEntry("3 * 3", 9)], next.History);
    }

    [Fact]
    public void The_oldest_line_leaves_a_full_history()
    {
        ImmutableList<HistoryEntry> full = [.. Enumerable.Range(1, CalculatorState.HistoryLimit).Select(i => new HistoryEntry($"{i}", i))];

        CalculatorState next = Reducers.Evaluated(new CalculatorState { History = full }, new EvaluatedAction("21", 21));

        Assert.Equal([.. full.Skip(1), new HistoryEntry("21", 21)], next.History);
    }

    [Fact]
    public void A_failure_is_shown() =>
        Assert.Equal(s_state with { Error = "no", IsBusy = false }, Reducers.Failed(s_state, new FailedAction("no")));

    [Fact]
    public void The_memory_adds_clears_and_recalls()
    {
        Assert.Equal(s_state with { Memory = 14 }, Reducers.MemoryAdd(s_state));
        Assert.Equal(s_state with { Memory = 0 }, Reducers.MemoryClear(s_state));
        Assert.Equal(s_state with { Answer = 10 }, Reducers.MemoryRecall(s_state));
    }

    [Fact]
    public void The_history_is_cleared() => Assert.Equal(s_state with { History = [] }, Reducers.ClearHistory(s_state));
}
