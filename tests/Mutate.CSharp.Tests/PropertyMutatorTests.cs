using System.Diagnostics;
using MutateNet.Core;

namespace MutateNet.CSharp.Tests;

/// <summary>
/// The mutated source. Every test mutates it again: a result that tests share is made once per process, and then each mutant of
/// the code that makes it needs a new process and every test (see docs/static-mutants.md).
/// </summary>
public abstract class PropertySample
{
    private protected const string Source = """
        using System;
        using System.Collections.Concurrent;
        using System.Collections.Generic;
        using System.Threading;

        namespace Sample;

        public enum State { Draft, Sent, Settled }

        [Flags]
        public enum Options { None = 0, A = 1, B = 2 }

        public sealed class Pair(int a, int b) : IEquatable<Pair>
        {
            public int A => a;
            public int B => b;
            public bool Equals(Pair? other) => other is not null && A == other.A && B == other.B;
            public override bool Equals(object? obj) => Equals(obj as Pair);
            public override int GetHashCode() => (a * 31) ^ b;
        }

        public static class P
        {
            private static readonly object s_gate = new();
            private static int s_count;

            public static int Minus(int a, int b) => a - b;
            public static int Plus(int a, int b) => a + b;
            public static string Join(string a, string b) => a + b;
            public static int Call(int a, int b) => Minus(a, b);
            public static int Largest(int a, int b) => Math.Max(a, b);
            public static int Order(int a, int b) => a.CompareTo(b);
            public static void Fail(string a) => throw new ArgumentException(a, nameof(a));

            public static string Queue()
            {
                var list = new List<int> { 1, 2 };
                list.Add(3);
                return string.Join(",", list);
            }

            public static int Twice()
            {
                var map = new Dictionary<string, int>();
                map["k"] = 1;
                map["k"] = 2;
                return map["k"];
            }

            public static int Steps(int x)
            {
                x += 3;
                x *= 2;
                return x;
            }

            public static State Send() => State.Sent;
            public static bool IsSent(State s) => s == State.Sent;
            public static Options Choose() => Options.A;

            public static int Count(int threads)
            {
                s_count = 0;
                Together(threads, () => Interlocked.Increment(ref s_count));
                return s_count;
            }

            public static int Locked(int threads)
            {
                int failed = 0;
                int total = 0;
                Together(threads, () =>
                {
                    try
                    {
                        lock (s_gate)
                        {
                            total++;
                        }
                    }
                    catch (InvalidOperationException)
                    {
                        Interlocked.Add(ref failed, 1);
                    }
                });
                return failed;
            }

            public static int ReadLocked()
            {
                lock (s_gate)
                {
                    return s_count;
                }
            }

            public static int Made(int threads)
            {
                int made = 0;
                var map = new ConcurrentDictionary<int, int>();
                Together(threads, () => map.AddOrUpdate(1, 1, (_, n) => n + 1));
                made = map[1];
                return made;
            }

            public static double Rounded(double x) => Math.Round(x, 1, MidpointRounding.ToEven);

            public static int Loop(int n)
            {
                int sum = 0;
                for (int i = 0; i < n; i++)
                {
                    sum += i;
                }

                return sum;
            }

            private static void Together(int threads, Action work)
            {
                using var start = new Barrier(threads);
                var all = new Thread[threads];
                for (int i = 0; i < threads; i++)
                {
                    all[i] = new Thread(() => { start.SignalAndWait(); work(); });
                    all[i].Start();
                }

                foreach (Thread thread in all)
                {
                    thread.Join();
                }
            }
        }
        """;

    private static readonly MutationFilter s_property = MutationFilter.All with { Profile = MutatorProfile.Default, IncludeMutators = ["property.*"] };

    private protected CSharpMutationResult Result => field ??= TestCompiler.Mutate(Source, s_property);

    private protected Mutant[] Of(string id, string? original = null) =>
        [.. Result.Mutants.Where(m => m.MutatorId == "property." + id && (original is null || m.OriginalText.Contains(original, StringComparison.Ordinal)))];

    private protected object? Call(Mutant? mutant, string method, params object?[] args)
    {
        using MutatedAssembly assembly = TestCompiler.Load(Result);
        return assembly.Call(mutant?.Id ?? 0, "Sample.P", method, args);
    }
}

/// <summary>The property.* mutators, which FsCheck and CsCheck tests turn on.</summary>
public sealed class PropertyMutatorTests : PropertySample
{
    [Fact]
    public void They_are_off_until_included_whatever_the_profile_or_level()
    {
        foreach (MutationFilter filter in (MutationFilter[])[MutationFilter.All, MutationFilter.All with { Profile = MutatorProfile.All }, MutationFilter.All with { Level = MutationLevel.Complete }])
        {
            Assert.DoesNotContain(TestCompiler.Mutate(Source, filter).Mutants, m => m.MutatorId.StartsWith("property.", StringComparison.Ordinal));
        }
    }

    [Fact]
    public void An_assembly_without_them_does_not_get_their_runtime()
    {
        using MutatedAssembly without = TestCompiler.Load(TestCompiler.Mutate(Source));
        using MutatedAssembly with = TestCompiler.Load(Result);

        without.Assembly.GetType("MutateNet.Runtime.PropertyMutants").ShouldBeNull();
        with.Assembly.GetType("MutateNet.Runtime.PropertyMutants").ShouldNotBeNull();
    }

    [Fact]
    public void Every_mutator_finds_its_code_and_compiles_without_rollback()
    {
        Assert.Multiple(
            () => Result.UnresolvedErrors.ShouldBeEmpty(),
            () => Result.RollbackRounds.ShouldBe(0),
            () => Result.Mutants.Select(m => m.MutatorId).Where(id => id.StartsWith("property.", StringComparison.Ordinal)).Distinct().Order(StringComparer.Ordinal).ShouldBe([
                    "property.algebra.reverse-compare", "property.algebra.swap-arguments", "property.algebra.swap-operands",
                    "property.equality.identity-hash", "property.equality.ignore-member", "property.equality.reference-equals",
                    "property.metamorphic.swap-statements",
                    "property.parallel.check-then-act", "property.parallel.interlocked-to-plain", "property.parallel.remove-lock",
                    "property.performance.slow-down",
                    "property.regression.midpoint-rounding", "property.regression.remove-rounding", "property.regression.single-precision",
                    "property.specification.wrong-state",
                    "property.stateful.keep-first-value", "property.stateful.other-end",
                ]));
    }

    [Fact]
    public void Algebra_swaps_operands_arguments_and_comparisons()
    {
        Assert.Equal(-3, Call(Of("algebra.swap-operands", "a - b").Single(), "Minus", 5, 2));
        Assert.Equal("yx", Call(Of("algebra.swap-operands", "a + b").Single(), "Join", "x", "y"));
        Assert.Equal(-3, Call(Of("algebra.swap-arguments", "Minus(a, b)").Single(), "Call", 5, 2));
        Assert.Equal(-1, Call(Of("algebra.reverse-compare").Single(), "Order", 5, 2));
    }

    [Fact]
    public void Algebra_leaves_calls_alone_where_the_order_says_nothing()
    {
        Assert.Empty(Of("algebra.swap-arguments", "Math.Max"));
        Assert.Empty(Of("algebra.swap-arguments", "ArgumentException"));
        // int a + b is the same either way: only the string + is swapped.
        Assert.Single(Of("algebra.swap-operands", "a + b"));
    }

    [Fact]
    public void Stateful_adds_at_the_other_end_and_loses_second_writes()
    {
        Assert.Equal("3,1,2", Call(Of("stateful.other-end", "list.Add").Single(), "Queue"));
        Assert.Equal(1, Call(Of("stateful.keep-first-value", "= 2").Single(), "Twice"));
        Assert.Equal(2, Call(null, "Twice"));
    }

    [Fact]
    public void Metamorphic_swaps_statements_that_use_the_same_state()
    {
        Assert.Equal(8, Call(null, "Steps", 1));
        Assert.Equal(5, Call(Of("metamorphic.swap-statements", "x += 3").Single(), "Steps", 1));
    }

    [Fact]
    public void Specification_replaces_states_where_they_go_somewhere()
    {
        Mutant mutant = Assert.Single(Of("specification.wrong-state"));

        Assert.Equal("State.Settled", mutant.ReplacementText);
        Assert.Equal("Settled", Call(mutant, "Send")!.ToString());
    }

    [Fact]
    public void Parallel_mutants_never_fail_on_one_thread()
    {
        Assert.Equal(1, Call(Of("parallel.interlocked-to-plain", "Increment").Single(), "Count", 1));
        Assert.Equal(0, Call(Of("parallel.remove-lock").Single(), "Locked", 1));
        Assert.Equal(1, Call(Of("parallel.check-then-act").Single(), "Made", 1));
    }

    [Fact]
    public void Equality_mutants_break_the_contract_of_Equals_and_GetHashCode()
    {
        using MutatedAssembly assembly = TestCompiler.Load(Result);
        Type pair = assembly.Assembly.GetType("Sample.Pair", throwOnError: true)!;
        object New(int a, int b) => Activator.CreateInstance(pair, a, b)!;
        bool Equal(object x, object y) => (bool)pair.GetMethod("Equals", [pair])!.Invoke(x, [y])!;

        assembly.Activate(Of("equality.identity-hash").Single().Id);
        New(1, 2).GetHashCode().ShouldNotBe(New(1, 2).GetHashCode());
        assembly.Activate(Of("equality.reference-equals", "A == other.A").Single().Id);
        Equal(New(1, 2), New(1, 2)).ShouldBeFalse();
        assembly.Activate(Of("equality.ignore-member", "B == other.B").Single().Id);
        Equal(New(1, 2), New(1, 9)).ShouldBeTrue();
        assembly.Activate(0);
        Assert.Multiple(
            () => Equal(New(1, 2), New(1, 9)).ShouldBeFalse(),
            () => Equal(New(1, 2), New(1, 2)).ShouldBeTrue(),
            // The null check is no member.
            () => Of("equality.ignore-member").Length.ShouldBe(2));
    }

    [Fact]
    public void Regression_mutants_change_the_last_digits()
    {
        Assert.Equal(0.2, Call(null, "Rounded", 0.25));
        Assert.Equal(0.3, Call(Of("regression.midpoint-rounding").Single(), "Rounded", 0.25));
        Assert.Equal(0.25, Call(Of("regression.remove-rounding").Single(), "Rounded", 0.25));
        Assert.Equal((double)0.2f, Call(Of("regression.single-precision").Single(), "Rounded", 0.25));
    }

    /// <summary>
    /// These mutants wait some milliseconds for the other thread, which has to get a core in that time, or are measured against a
    /// clock: no other test runs beside them.
    /// </summary>
    [CollectionDefinition(nameof(ThreadsMeet), DisableParallelization = true)]
    public sealed class ThreadsMeet;

    [Collection(nameof(ThreadsMeet))]
    public sealed class WithThreads : PropertySample
    {
        [Fact]
        public void Parallel_mutants_fail_when_threads_meet()
        {
            Mutant interlocked = Of("parallel.interlocked-to-plain", "Increment").Single();
            Mutant unlocked = Of("parallel.remove-lock").Single(); // not the lock around a read
            Mutant dictionary = Of("parallel.check-then-act").Single();
            // Every time on a machine with a core to spare. On a busy one the other thread sometimes comes too late.
            int Failures(Func<bool> fails) => Enumerable.Range(0, 20).Count(_ => fails());
            Assert.Multiple(
                () => Failures(() => (int)Call(interlocked, "Count", 2)! < 2).ShouldBeInRange(10, 20),
                () => Failures(() => (int)Call(unlocked, "Locked", 2)! > 0).ShouldBeInRange(10, 20),
                () => Failures(() => (int)Call(dictionary, "Made", 2)! < 2).ShouldBeInRange(10, 20),
                () => Call(null, "Count", 2).ShouldBe(2),
                () => Call(null, "Locked", 2).ShouldBe(0),
                () => Call(null, "Made", 2).ShouldBe(2));
        }

        [Fact]
        public void Performance_mutant_takes_longer_and_returns_the_same()
        {
            using MutatedAssembly assembly = TestCompiler.Load(Result);
            Mutant slow = Of("performance.slow-down", "i < n").Single();
            // The fastest of a few calls: any one of them can be held up by whatever else the machine does.
            TimeSpan Fastest(int mutant) => Enumerable.Range(0, 5).Min(_ =>
            {
                long start = Stopwatch.GetTimestamp();
                assembly.Call(mutant, "Sample.P", "Loop", 100_000).ShouldBe(704_982_704);
                return Stopwatch.GetElapsedTime(start);
            });

            (Fastest(slow.Id) > Fastest(0) * 3).ShouldBeTrue();
        }
    }
}
