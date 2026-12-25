using System.Collections.Immutable;
using Fluxor;

namespace Calculator.Store;

public static class Reducers
{
    [ReducerMethod(typeof(EvaluateAction))]
    public static CalculatorState Evaluate(CalculatorState state) => state with { IsBusy = true, Error = null };

    [ReducerMethod]
    public static CalculatorState Evaluated(CalculatorState state, EvaluatedAction action)
    {
        ImmutableList<HistoryEntry> history = state.History.Add(new HistoryEntry(action.Expression.Trim(), action.Result));
        if (history.Count > CalculatorState.HistoryLimit)
        {
            history = history.RemoveAt(0);
        }

        return state with { IsBusy = false, Answer = action.Result, History = history };
    }

    [ReducerMethod]
    public static CalculatorState Failed(CalculatorState state, FailedAction action) => state with { IsBusy = false, Error = action.Message };

    [ReducerMethod(typeof(MemoryAddAction))]
    public static CalculatorState MemoryAdd(CalculatorState state) => state with { Memory = state.Memory + state.Answer };

    [ReducerMethod(typeof(MemoryClearAction))]
    public static CalculatorState MemoryClear(CalculatorState state) => state with { Memory = 0 };

    [ReducerMethod(typeof(MemoryRecallAction))]
    public static CalculatorState MemoryRecall(CalculatorState state) => state with { Answer = state.Memory };

    [ReducerMethod(typeof(ClearHistoryAction))]
    public static CalculatorState ClearHistory(CalculatorState state) => state with { History = [] };
}
