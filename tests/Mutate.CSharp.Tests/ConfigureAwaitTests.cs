using MutateNet.Core;
using MutateNet.Testing;
using System.Reflection;

namespace MutateNet.CSharp.Tests;

/// <summary>
/// ConfigureAwait(false) gets a mutant whose outcome does not depend on timing: with a context captured at the await,
/// something is sent back to it every time, even when the task is already done; without one, the mutant awaits as the
/// original does.
/// </summary>
public sealed class ConfigureAwaitTests
{
    private const string Source = """
        using System.Threading.Tasks;

        namespace Sample;

        public static class Io
        {
            public static int Suspends() => SuspendsAsync().GetAwaiter().GetResult();

            public static int AlreadyDone() => AlreadyDoneAsync().GetAwaiter().GetResult();

            public static int Value() => ValueAsync().GetAwaiter().GetResult();

            public static int ValueTaskSuspends() => ValueTaskAsync().GetAwaiter().GetResult();

            public static int Faults() => FaultsAsync().GetAwaiter().GetResult();

            private static async Task<int> SuspendsAsync()
            {
                await Task.Delay(1).ConfigureAwait(false);
                return 1;
            }

            private static async Task<int> AlreadyDoneAsync()
            {
                await Task.CompletedTask.ConfigureAwait(false);
                return 2;
            }

            private static async Task<int> ValueAsync() => await Task.Run(() => 3).ConfigureAwait(false);

            private static async Task<int> FaultsAsync() => await Task.FromException<int>(new System.ArgumentException("own")).ConfigureAwait(false);

            private static async ValueTask<int> ValueTaskAsync() => await new ValueTask<int>(Task.Run(() => 4)).ConfigureAwait(false);
        }
        """;

    private static readonly string[] s_netCore = ["NETCOREAPP"];

    private static readonly MutationFilter s_capture = MutationFilter.All;

    [Fact]
    public void ConfigureAwait_false_is_mutated_by_default_and_can_be_excluded()
    {
        static int Mutants(MutationFilter filter) =>
            TestCompiler.Mutate(Source, filter, s_netCore).Mutants.Count(m => m.MutatorId is "async.configure-await-capture" or "bool.false-to-true");

        Assert.Equal(5, Mutants(MutationFilter.All));
        Assert.Equal(0, Mutants(new MutationFilter { ExcludeMutators = ["async.configure-await-capture"] }));
    }

    [Fact]
    public void ConfigureAwait_false_gets_the_capture_mutant_instead_of_a_flag_flip()
    {
        var mutants = TestCompiler.Mutate(Source, s_capture, preprocessorSymbols: s_netCore).Mutants;
        Assert.Equal(5, mutants.Count(m => m.MutatorId == "async.configure-await-capture"));
        Assert.DoesNotContain(mutants, m => m.MutatorId == "bool.false-to-true");
    }

    [Fact]
    public void ConfigureAwait_true_gets_the_release_mutant_instead_of_a_flag_flip()
    {
        var mutants = TestCompiler.Mutate("""
            using System.Threading.Tasks;
            public static class C { public static async Task M() => await Task.Delay(1).ConfigureAwait(true); }
            """).Mutants;
        Assert.Single(mutants, m => m.MutatorId == "async.configure-await-release");
        Assert.DoesNotContain(mutants, m => m.MutatorId is "bool.true-to-false" or "async.configure-await-capture");
    }

    [Fact]
    public void ValueTask_is_mutated_only_where_the_runtime_has_its_overloads()
    {
        // netstandard2.0 has no ValueTask in the base library, so the runtime leaves those overloads out.
        var mutants = TestCompiler.Mutate(Source, s_capture).Mutants;
        Assert.Equal(4, mutants.Count(m => m.MutatorId == "async.configure-await-capture"));
    }

    [Fact]
    public void With_a_context_every_run_goes_back_to_it_and_keeps_the_task_outcome()
    {
        CSharpMutationResult result = TestCompiler.Mutate(Source, s_capture, preprocessorSymbols: s_netCore);
        Assert.Empty(result.UnresolvedErrors);
        using MutatedAssembly assembly = TestCompiler.Load(result);

        // The same on every run, whether the task is still running when awaited or not.
        for (int run = 0; run < 50; run++)
        {
            foreach ((string method, int value) in s_methods)
            {
                Assert.Equal((value, false), Call(assembly, 0, method));
                Assert.Equal((value, true), Call(assembly, Id(result, method), method));
            }
        }

        foreach (int id in new[] { 0, Id(result, "Faults") })
        {
            var own = Assert.Throws<TargetInvocationException>(() => Call(assembly, id, "Faults"));
            Assert.Equal("own", Assert.IsType<ArgumentException>(own.InnerException).Message);
        }

        static (object? Value, bool Back) Call(MutatedAssembly assembly, int id, string method)
        {
            var context = new CountingContext();
            object? value = context.Call(() => assembly.Call(id, "Sample.Io", method));
            return (value, context.Posts > 0);
        }
    }

    [Fact]
    public async Task Without_a_context_the_mutant_awaits_as_the_original_does()
    {
        CSharpMutationResult result = TestCompiler.Mutate(Source, s_capture, preprocessorSymbols: s_netCore);
        using MutatedAssembly assembly = TestCompiler.Load(result);

        await Task.Run(() =>
        {
            foreach ((string method, int value) in s_methods)
            {
                Assert.Equal(value, assembly.Call(Id(result, method), "Sample.Io", method));
            }
        }, TestContext.Current.CancellationToken);
    }

    private static readonly (string Method, int Value)[] s_methods = [("Suspends", 1), ("AlreadyDone", 2), ("Value", 3), ("ValueTaskSuspends", 4)];

    private static int Id(CSharpMutationResult result, string method) =>
        result.Mutants.Single(m => m.MutatorId == "async.configure-await-capture" && m.Location.StartLine == LineOf(method.Replace("Suspends", "", StringComparison.Ordinal) switch
        {
            "" => "SuspendsAsync",
            string name => name + "Async",
        })).Id;

    /// <summary>The line (1-based) of the await in the named method of <see cref="Source"/>.</summary>
    private static int LineOf(string method)
    {
        string[] lines = Source.Split('\n');
        int declaration = Array.FindIndex(lines, l => l.Contains($"async ", StringComparison.Ordinal) && l.Contains($" {method}()", StringComparison.Ordinal));
        return Array.FindIndex(lines, declaration, l => l.Contains("await", StringComparison.Ordinal)) + 1;
    }
}
