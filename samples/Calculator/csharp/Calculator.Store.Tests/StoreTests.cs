using Fluxor;
using Microsoft.Extensions.DependencyInjection;

namespace Calculator.Store.Tests;

/// <summary>The whole store: actions go in, and reducers, effects and middleware make the state.</summary>
public sealed class StoreTests : IAsyncLifetime
{
    private readonly ServiceProvider _services = new ServiceCollection()
        .AddFluxor(o => o.ScanAssemblies(typeof(CalculatorState).Assembly).AddMiddleware<BusyMiddleware>())
        .BuildServiceProvider();

    private IDispatcher Dispatcher => _services.GetRequiredService<IDispatcher>();

    private CalculatorState State => _services.GetRequiredService<IState<CalculatorState>>().Value;

    public async ValueTask InitializeAsync() => await _services.GetRequiredService<IStore>().InitializeAsync();

    public async ValueTask DisposeAsync() => await _services.DisposeAsync();

    [Fact]
    public void A_question_is_answered()
    {
        Dispatcher.Dispatch(new EvaluateAction("2 * pi"));
        Dispatcher.Dispatch(new EvaluateAction("ans / 2 + e"));

        Assert.Equal(Math.PI + Math.E, State.Answer, 12);
        Assert.Equal(2, State.History.Count);
        Assert.False(State.IsBusy);
    }

    [Fact]
    public void A_mistake_is_reported_and_leaves_the_answer()
    {
        Dispatcher.Dispatch(new EvaluateAction("3"));
        Dispatcher.Dispatch(new EvaluateAction("1 / 0"));

        Assert.Equal(3, State.Answer);
        Assert.NotNull(State.Error);
        Assert.False(State.IsBusy);
    }

    [Fact]
    public async Task A_question_waits_for_the_answer_before_it()
    {
        var middleware = new BusyMiddleware();
        var store = _services.GetRequiredService<IStore>();
        await middleware.InitializeAsync(Dispatcher, store);
        var question = new EvaluateAction("1");

        Assert.True(middleware.MayDispatchAction(question));

        store.Features.Values.Single(f => f.GetState() is CalculatorState).RestoreState(new CalculatorState { IsBusy = true });

        Assert.False(middleware.MayDispatchAction(question));
        Assert.True(middleware.MayDispatchAction(new MemoryAddAction()));
    }
}
