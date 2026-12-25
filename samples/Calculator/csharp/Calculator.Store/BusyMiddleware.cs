using Fluxor;

namespace Calculator.Store;

/// <summary>Drops a question that is asked while the one before it has no answer.</summary>
public sealed class BusyMiddleware : Middleware
{
    private IStore? _store;

    public override Task InitializeAsync(IDispatcher dispatcher, IStore store)
    {
        _store = store;
        return Task.CompletedTask;
    }

    public override bool MayDispatchAction(object action) =>
        action is not EvaluateAction
        || _store!.Features.Values.Select(f => f.GetState()).OfType<CalculatorState>().All(s => !s.IsBusy);
}
