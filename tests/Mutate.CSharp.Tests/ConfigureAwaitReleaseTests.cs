using System.Reflection;

namespace MutateNet.CSharp.Tests;

/// <summary>
/// ConfigureAwait(true) gets a mutant whose outcome does not depend on timing: with a context captured at the await,
/// the code after it runs off that context every time, even when the task is already done; without one, the mutant
/// awaits as the original does.
/// </summary>
public sealed class ConfigureAwaitReleaseTests
{
    private const string Source = """
        using System;
        using System.Collections.Concurrent;
        using System.Threading;
        using System.Threading.Tasks;

        namespace Sample;

        public static class Io
        {
            // Each returns its value and whether the code after the await ran on the context it started on.
            public static string Suspends() => Pump.Run(async () => { await Task.Delay(1).ConfigureAwait(true); return "1:" + Pump.OnPump; });

            public static string AlreadyDone() => Pump.Run(async () => { await Task.CompletedTask.ConfigureAwait(true); return "2:" + Pump.OnPump; });

            public static string Value() => Pump.Run(async () => { int v = await Task.Run(() => 3).ConfigureAwait(true); return v + ":" + Pump.OnPump; });

            public static string ValueTaskSuspends() => Pump.Run(async () => { int v = await new ValueTask<int>(Task.Run(() => 4)).ConfigureAwait(true); return v + ":" + Pump.OnPump; });

            public static string Faults() => Pump.Run(async () => { await Task.FromException(new ArgumentException("own")).ConfigureAwait(true); return "unreachable"; });

            public static string Scheduler()
            {
                var exclusive = new ConcurrentExclusiveSchedulerPair().ExclusiveScheduler;
                return Task.Factory.StartNew(async () =>
                {
                    int v = await Task.FromResult(5).ConfigureAwait(true);
                    return v + ":" + (TaskScheduler.Current == exclusive);
                }, CancellationToken.None, TaskCreationOptions.None, exclusive).Unwrap().GetAwaiter().GetResult();
            }

            public static string NoContext() => NoContextAsync().GetAwaiter().GetResult();

            private static async Task<string> NoContextAsync()
            {
                int v = await Task.Run(() => 6).ConfigureAwait(true);
                return v + ":" + (SynchronizationContext.Current == null);
            }
        }

        /// <summary>A single-threaded context, as a UI thread has: everything posted runs on the thread in Run.</summary>
        public sealed class Pump : SynchronizationContext
        {
            private readonly BlockingCollection<(SendOrPostCallback, object?)> _queue = new();

            public static bool OnPump => Current is Pump;

            public override void Post(SendOrPostCallback d, object? state) => _queue.Add((d, state));

            public static string Run(Func<Task<string>> body)
            {
                var previous = Current;
                var pump = new Pump();
                SetSynchronizationContext(pump);
                try
                {
                    Task<string> task = body();
                    task.ContinueWith(_ => pump._queue.CompleteAdding(), TaskScheduler.Default);
                    foreach (var (d, state) in pump._queue.GetConsumingEnumerable())
                    {
                        d(state);
                    }

                    return task.GetAwaiter().GetResult();
                }
                finally
                {
                    SetSynchronizationContext(previous);
                }
            }
        }
        """;

    private static readonly string[] s_netCore = ["NETCOREAPP"];

    [Fact]
    public void Every_ConfigureAwait_true_gets_the_release_mutant()
    {
        var mutants = TestCompiler.Mutate(Source, preprocessorSymbols: s_netCore).Mutants;
        Assert.Equal(7, mutants.Count(m => m.MutatorId == "async.configure-await-release"));
        Assert.DoesNotContain(mutants, m => m.MutatorId == "bool.true-to-false");
    }

    [Fact]
    public void With_a_context_the_code_after_the_await_always_runs_off_it_and_keeps_the_task_outcome()
    {
        CSharpMutationResult result = TestCompiler.Mutate(Source, preprocessorSymbols: s_netCore);
        Assert.Empty(result.UnresolvedErrors);
        using MutatedAssembly assembly = TestCompiler.Load(result);
        int Id(string method) => result.Mutants.Single(m => m.MutatorId == "async.configure-await-release" && m.Location.StartLine == LineOf(method)).Id;

        // The same result on every run, whether the task is still running when awaited or already done.
        for (int run = 0; run < 50; run++)
        {
            Assert.Equal("1:True", assembly.Call(0, "Sample.Io", "Suspends"));
            Assert.Equal("2:True", assembly.Call(0, "Sample.Io", "AlreadyDone"));
            Assert.Equal("3:True", assembly.Call(0, "Sample.Io", "Value"));
            Assert.Equal("4:True", assembly.Call(0, "Sample.Io", "ValueTaskSuspends"));
            Assert.Equal("5:True", assembly.Call(0, "Sample.Io", "Scheduler"));

            Assert.Equal("1:False", assembly.Call(Id("Suspends"), "Sample.Io", "Suspends"));
            Assert.Equal("2:False", assembly.Call(Id("AlreadyDone"), "Sample.Io", "AlreadyDone"));
            Assert.Equal("3:False", assembly.Call(Id("Value"), "Sample.Io", "Value"));
            Assert.Equal("4:False", assembly.Call(Id("ValueTaskSuspends"), "Sample.Io", "ValueTaskSuspends"));
            Assert.Equal("5:False", assembly.Call(Id("Scheduler"), "Sample.Io", "Scheduler"));
        }

        foreach (int id in new[] { 0, Id("Faults") })
        {
            var own = Assert.Throws<TargetInvocationException>(() => assembly.Call(id, "Sample.Io", "Faults"));
            Assert.Equal("own", Assert.IsType<ArgumentException>(own.InnerException).Message);
        }
    }

    [Fact]
    public void Without_a_context_the_mutant_awaits_as_the_original_does()
    {
        CSharpMutationResult result = TestCompiler.Mutate(Source, preprocessorSymbols: s_netCore);
        using MutatedAssembly assembly = TestCompiler.Load(result);
        int id = result.Mutants.Single(m => m.MutatorId == "async.configure-await-release" && m.Location.StartLine == LineOf("NoContextAsync")).Id;

        Assert.Equal("6:True", assembly.Call(0, "Sample.Io", "NoContext"));
        Assert.Equal("6:True", assembly.Call(id, "Sample.Io", "NoContext"));
    }

    /// <summary>The line (1-based) of the first ConfigureAwait(true) at or after the named method in <see cref="Source"/>.</summary>
    private static int LineOf(string method)
    {
        string[] lines = Source.Split('\n');
        int declaration = Array.FindIndex(lines, l => l.Contains($" {method}()", StringComparison.Ordinal));
        return Array.FindIndex(lines, declaration, l => l.Contains("ConfigureAwait(true)", StringComparison.Ordinal)) + 1;
    }
}
