using MutateNet.Core;
using System.Reflection;

namespace MutateNet.CSharp.Tests;

/// <summary>
/// ConfigureAwait(false) gets a mutant whose outcome depends neither on the test host nor on timing: while it is
/// active, every await it reaches fails once its task completes, and the task's own exception still comes first.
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

    private static readonly MutationFilter s_capture = new() { IncludeMutators = ["async.configure-await-capture"] };

    [Fact]
    public void ConfigureAwait_false_is_left_alone_unless_the_capture_mutant_is_included()
    {
        static int Mutants(MutationFilter filter) =>
            TestCompiler.Mutate(Source, filter, s_netCore).Mutants.Count(m => m.MutatorId is "async.configure-await-capture" or "bool.false-to-true");

        // Being reached is enough to kill it, so by default it would count as caught what no test checks.
        Assert.Equal(0, Mutants(MutationFilter.All));
        Assert.Equal(5, Mutants(new MutationFilter { IncludeMutators = ["async.*"] }));
        Assert.Equal(0, Mutants(new MutationFilter { IncludeMutators = ["async.*"], ExcludeMutators = ["async.configure-await-capture"] }));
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
    public void Every_await_the_mutant_reaches_fails_and_the_task_exception_comes_first()
    {
        CSharpMutationResult result = TestCompiler.Mutate(Source, s_capture, preprocessorSymbols: s_netCore);
        Assert.Empty(result.UnresolvedErrors);
        using MutatedAssembly assembly = TestCompiler.Load(result);
        int Id(string method) => result.Mutants.Single(m => m.MutatorId == "async.configure-await-capture" && m.Location.StartLine == LineOf(method)).Id;

        Assert.Equal(1, assembly.Call(0, "Sample.Io", "Suspends"));
        Assert.Equal(2, assembly.Call(0, "Sample.Io", "AlreadyDone"));
        Assert.Equal(3, assembly.Call(0, "Sample.Io", "Value"));
        Assert.Equal(4, assembly.Call(0, "Sample.Io", "ValueTaskSuspends"));

        // The same result on every run, whether the task is still running when awaited or not.
        for (int run = 0; run < 50; run++)
        {
            AssertCaptured(() => assembly.Call(Id("SuspendsAsync"), "Sample.Io", "Suspends"));
            AssertCaptured(() => assembly.Call(Id("AlreadyDoneAsync"), "Sample.Io", "AlreadyDone"));
            AssertCaptured(() => assembly.Call(Id("ValueAsync"), "Sample.Io", "Value"));
            AssertCaptured(() => assembly.Call(Id("ValueTaskAsync"), "Sample.Io", "ValueTaskSuspends"));
        }

        var own = Assert.Throws<TargetInvocationException>(() => assembly.Call(Id("FaultsAsync"), "Sample.Io", "Faults"));
        Assert.Equal("own", Assert.IsType<ArgumentException>(own.InnerException).Message);
    }

    /// <summary>The line (1-based) of the await in the named method of <see cref="Source"/>.</summary>
    private static int LineOf(string method)
    {
        string[] lines = Source.Split('\n');
        int declaration = Array.FindIndex(lines, l => l.Contains($"async ", StringComparison.Ordinal) && l.Contains($" {method}()", StringComparison.Ordinal));
        return Array.FindIndex(lines, declaration, l => l.Contains("await", StringComparison.Ordinal)) + 1;
    }

    private static void AssertCaptured(Action call)
    {
        var error = Assert.Throws<TargetInvocationException>(call);
        var inner = Assert.IsType<InvalidOperationException>(error.InnerException);
        Assert.Contains("ConfigureAwait(false) removed", inner.Message, StringComparison.Ordinal);
    }
}
