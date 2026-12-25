using MutateNet.Core;

namespace MutateNet.CSharp.Tests;

/// <summary>What the store.* mutators make of every form of a Fluxor store they handle, and of the forms they leave alone.</summary>
public sealed class FluxorMutantListTests
{
    // The shapes of Fluxor 6.11, without the package.
    private const string Fluxor = """
        using System;
        using System.Threading.Tasks;
        using Fluxor;
        namespace Fluxor
        {
            [AttributeUsage(AttributeTargets.Method)] public class ReducerMethodAttribute(Type? actionType = null) : Attribute { public Type? ActionType => actionType; }
            [AttributeUsage(AttributeTargets.Method)] public class EffectMethodAttribute(Type? actionType = null) : Attribute { public Type? ActionType => actionType; }
            public interface IDispatcher { void Dispatch(object action); }
            public interface IReducer<TState> { TState Reduce(TState state, object action); }
            public abstract class Reducer<TState, TAction> : IReducer<TState>
            {
                public abstract TState Reduce(TState state, TAction action);
                TState IReducer<TState>.Reduce(TState state, object action) => throw new Exception();
            }
            public interface IEffect { Task HandleAsync(object action, IDispatcher dispatcher); }
            public abstract class Effect<TAction> { public abstract Task HandleAsync(TAction action, IDispatcher dispatcher); }
            public abstract class Middleware { public virtual bool MayDispatchAction(object action) => true; }
        }

        """;

    [Fact]
    public void Reducers_that_copy_a_record() => MutantList.Check(
        Fluxor + """
        public record State(int Count, string Name, State? Inner = null);
        public class Add { public int By; }
        public static class Reducers
        {
            [ReducerMethod] public static State One(State state, Add action) => state with { Count = action.By };
            [ReducerMethodAttribute(typeof(Add))] public static State Two(State state) { return state with { Count = 1, Name = "x" }; }
            [Fluxor.ReducerMethod] public static State Sometimes(State state, Add action) => action.By > 0 ? state with { Count = action.By } : state;
            [ReducerMethod] public static State Arms(State state, Add action) => action.By switch { 1 => state with { Count = 9 }, _ => state };
            [ReducerMethod] public static State Same(State state, Add action) => state;
            [ReducerMethod] public static State Never(State state, Add action) => throw new Exception();
            [ReducerMethod] public static State Lambda(State state, Add action) { Func<State, State> f = s => { return s with { Count = 1 }; }; return f(state); }
            public static State NotOne(State state, Add action) => state with { Count = action.By, Name = "y" };
        }
        """,
        ["store."],
        [],
        """
        store.reducer.ignore-action: state with { Count = action.By } => state
        store.reducer.ignore-action: state with { Count = 1, Name = "x" } => state
        store.reducer.drop-update: state with { Count = 1, Name = "x" } => state with { Name = "x" }
        store.reducer.drop-update: state with { Count = 1, Name = "x" } => state with { Count = 1 }
        store.reducer.ignore-action: action.By switch { 1 => state with { Count = 9 }, _ => state } => state
        store.reducer.drop-update: state with { Count = 9 } => state
        store.reducer.ignore-action: f(state) => state
        """);

    [Fact]
    public void Reducers_that_build_a_new_state() => MutantList.Check(
        Fluxor + """
        public class State
        {
            public State(bool isLoading, string[] items) { IsLoading = isLoading; Items = items; }
            public State() { Items = []; }
            public State(int seconds, bool isLoading) { IsLoading = isLoading && seconds > 0; Items = []; }
            public bool IsLoading { get; init; }
            public string[] Items { get; init; }
            public int Total { get; init; }
        }
        public class Other { public int X; }
        public class Load; public class Loaded { public string[] Items = []; }
        public class LoadReducer : Reducer<State, Load> { public override State Reduce(State state, Load action) => new State(isLoading: true, items: []); }
        public class LoadedReducer : IReducer<State>
        {
            public State Reduce(State state, object action) => new(false, ((Loaded)action).Items);
            public State Reduce(State state, string text) => new() { Items = state.Items, Total = 3 };
        }
        public static class Reducers
        {
            [ReducerMethod] public static State Initialize(State state, Load action) => new() { IsLoading = state.IsLoading, Total = 3, Items = [] };
            [ReducerMethod] public static State Named(State state, Load action) => new State(1, true) { Total = 3 };
            [ReducerMethod] public static State OneChange(State state, Load action) => new(true, state.Items);
        }
        public class Plain { public State Reduce(State state, Load action) => new(true, []); }
        """,
        ["store."],
        [],
        """
        store.reducer.ignore-action: new State(isLoading: true, items: []) => state
        store.reducer.drop-update: true => state.IsLoading
        store.reducer.drop-update: [] => state.Items
        store.reducer.ignore-action: new(false, ((Loaded)action).Items) => state
        store.reducer.drop-update: false => state.IsLoading
        store.reducer.drop-update: ((Loaded)action).Items => state.Items
        store.reducer.ignore-action: new() { Items = state.Items, Total = 3 } => state
        store.reducer.ignore-action: new() { IsLoading = state.IsLoading, Total = 3, Items = [] } => state
        store.reducer.drop-update: 3 => state.Total
        store.reducer.drop-update: [] => state.Items
        store.reducer.ignore-action: new State(1, true) { Total = 3 } => state
        store.reducer.drop-update: true => state.IsLoading
        store.reducer.drop-update: 3 => state.Total
        store.reducer.ignore-action: new(true, state.Items) => state
        """);

    [Fact]
    public void Dispatching_effects_and_middleware() => MutantList.Check(
        Fluxor + """
        public class Load; public class Loaded;
        public class Page(IDispatcher dispatcher)
        {
            public void Click() => dispatcher.Dispatch(new Load());
            public Action Later() => () => dispatcher.Dispatch(new Load());
            public void Statement() { dispatcher.Dispatch(new Load()); }
        }
        public class Mediator { public void Dispatch(object action) { } public void Go() => Dispatch(1); public void Other(Mediator m) => m.Dispatch(1); }
        public class Effects
        {
            private static Task<int> Work() => Task.FromResult(1);
            [EffectMethod] public Task Arrow(Load action, IDispatcher dispatcher) => Work();
            [EffectMethod(typeof(Load))] public async Task Awaits(IDispatcher dispatcher) => await Work();
            [EffectMethod] public Task Block(Loaded action, IDispatcher dispatcher) { dispatcher.Dispatch(action); return Task.CompletedTask; }
            public Task NotOne(Load action) => Work();
        }
        public class LoadEffect : Effect<Load> { public override Task HandleAsync(Load action, IDispatcher dispatcher) { return Task.Delay(1); } }
        public class Gate(bool open) : Middleware
        {
            public override bool MayDispatchAction(object action) => open && action is Load;
        }
        public class Always : Middleware { public override bool MayDispatchAction(object action) { if (action is Load) return false; return base.MayDispatchAction(action); } }
        """,
        ["store."],
        ["store.*"],
        """
        store.dispatch.skip: dispatcher.Dispatch(new Load()) => { }
        store.dispatch.skip: dispatcher.Dispatch(new Load()) => { }
        store.dispatch.twice: dispatcher.Dispatch(new Load()); => { dispatcher.Dispatch(new Load()); dispatcher.Dispatch(new Load()); }
        store.effect.ignore-action: Work() => global::System.Threading.Tasks.Task.CompletedTask
        store.effect.ignore-action: Work() => global::System.Threading.Tasks.Task.CompletedTask
        store.dispatch.twice: dispatcher.Dispatch(action); => { dispatcher.Dispatch(action); dispatcher.Dispatch(action); }
        store.effect.ignore-action: Task.Delay(1) => global::System.Threading.Tasks.Task.CompletedTask
        store.middleware.allow-action: open && action is Load => true
        store.middleware.block-action: open && action is Load => false
        store.middleware.block-action: base.MayDispatchAction(action) => false
        """);

    [Fact]
    public void Removing_with_does_not_repeat_a_reducer_mutant() => MutantList.Check(
        Fluxor + """
        public record State(int Count, string Name);
        public static class Reducers
        {
            [ReducerMethod] public static State One(State state, string action) => state with { Count = 1 };
            [ReducerMethod] public static State Arms(State state, int action) => action switch { 1 => state with { Count = 9 }, 2 => state with { Count = 8, Name = "" }, _ => state };
            public static State Plain(State state) => state with { Count = 1 };
        }
        """,
        ["with."],
        ["with.*"],
        """
        with.remove: state with { Count = 8, Name = "" } => state
        with.remove: state with { Count = 1 } => state
        """);

    [Fact]
    public void A_skipped_dispatch_does_not_evaluate_the_action()
    {
        CSharpMutationResult result = TestCompiler.Mutate(Fluxor + """
            public static class Sample
            {
                private sealed class Recorder : IDispatcher { public int Count; public void Dispatch(object action) => Count++; }
                private static int s_created;
                private static object Create() { s_created++; return 1; }
                private static void Send(IDispatcher dispatcher) => dispatcher.Dispatch(Create());
                public static string Run() { s_created = 0; var r = new Recorder(); Send(r); return $"{r.Count} {s_created}"; }
            }
            """, new MutationFilter { IncludeMutators = ["store.*"] });
        using MutatedAssembly assembly = TestCompiler.Load(result);

        Assert.Equal("1 1", assembly.Call(0, "Sample", "Run"));
        Assert.Equal("0 0", assembly.Call(Assert.Single(result.Mutants, m => m.MutatorId == "store.dispatch.skip").Id, "Sample", "Run"));
    }
}
