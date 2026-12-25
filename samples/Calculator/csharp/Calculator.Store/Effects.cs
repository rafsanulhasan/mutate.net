using Fluxor;

namespace Calculator.Store;

/// <summary>Works an expression out and tells the store what came of it.</summary>
public sealed class Effects(IState<CalculatorState> state)
{
    [EffectMethod]
    public Task Evaluate(EvaluateAction action, IDispatcher dispatcher)
    {
        try
        {
            var variables = new Dictionary<string, double> { ["pi"] = Math.PI, ["e"] = Math.E, ["ans"] = state.Value.Answer };
            double result = new Parser(Tokenizer.Tokenize(action.Expression), variables).Evaluate();
            dispatcher.Dispatch(new EvaluatedAction(action.Expression, result));
        }
        catch (CalculatorException e)
        {
            dispatcher.Dispatch(new FailedAction(e.Message));
        }

        return Task.CompletedTask;
    }
}
