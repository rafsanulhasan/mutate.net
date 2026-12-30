using Shouldly;
using MutateNet.Core;

namespace MutateNet.CSharp.Tests;

/// <summary>Task.WhenAll, Task.WhenAny, Parallel.ForEach and Parallel.ForEachAsync: which mutants they get, and what those do on every run.</summary>
public sealed class ParallelTaskTests
{
    private const string Source = """
        using System;
        using System.Collections.Concurrent;
        using System.Collections.Generic;
        using System.Linq;
        using System.Threading;
        using System.Threading.Tasks;

        namespace Sample;

        public static class Work
        {
            private static T Get<T>(Func<Task<T>> run) => run().GetAwaiter().GetResult();

            private static string Try(Func<string> run)
            {
                try { return run(); }
                catch (Exception e) { return e.GetType().Name; }
            }

            // The results of tasks that are all done.
            public static string AllResults() => Get(async () => string.Join(",", await Task.WhenAll(Task.FromResult(1), Task.FromResult(2), Task.FromResult(3))));

            // The first task is done, the second never is before the check.
            public static string AllWaits() => Get(async () =>
            {
                var gate = new TaskCompletionSource();
                Task all = Task.WhenAll(new List<Task> { Task.CompletedTask, gate.Task });
                bool early = await Task.WhenAny(all, Task.Delay(100)) == all;
                gate.SetResult();
                return early.ToString();
            });

            public static string AllFails() => Try(() => Get(async () => { await Task.WhenAll(Task.CompletedTask, Task.FromException(new FormatException())); return "no failure"; }));

            public static string AllOfOneFails() => Try(() => Get(async () => { await Task.WhenAll(Task.FromException(new FormatException())); return "no failure"; }));

            public static string AllOfNone() => Get(async () => (await Task.WhenAll(new List<Task<int>>())).Length.ToString());

            public static string AnyOfDone() => Get(async () => (await await Task.WhenAny(Task.FromResult(1), Task.FromResult(2))).ToString());

            public static string AnyFails() => Try(() => Get(async () => { await Task.WhenAny(Task.CompletedTask, Task.FromException(new FormatException())); return "no failure"; }));

            public static string AnyIsEarly() => Get(async () =>
            {
                Task slow = Task.Delay(200);
                Task first = await Task.WhenAny(new[] { slow, Task.Delay(1) });
                return (first == slow).ToString();
            });

            public static string Loop()
            {
                var seen = new ConcurrentBag<int>();
                Parallel.ForEach(new[] { 1, 2, 3 }, seen.Add);
                return seen.Count.ToString();
            }

            public static string LoopAsync() => Get(async () =>
            {
                var seen = new ConcurrentBag<int>();
                await Parallel.ForEachAsync(Enumerable.Range(0, 5), async (i, token) => { await Task.Yield(); seen.Add(i); });
                return seen.Count.ToString();
            });

            public static string LoopStream() => Get(async () =>
            {
                var seen = new ConcurrentBag<int>();
                await Parallel.ForEachAsync(Numbers(), CancellationToken.None, (i, token) => { seen.Add(i); return default; });
                return seen.Count.ToString();
            });

            private static async IAsyncEnumerable<int> Numbers() { for (int i = 0; i < 4; i++) { await Task.Yield(); yield return i; } }

            public static string LoopFails() => Try(() => Get(async () =>
            {
                await Parallel.ForEachAsync(new[] { 1 }, new ParallelOptions { MaxDegreeOfParallelism = 2 }, (i, token) => throw new FormatException());
                return "no failure";
            }));

            public static string LoopIsCanceled() => Try(() => Get(async () =>
            {
                await Parallel.ForEachAsync(new[] { 1 }, new CancellationToken(true), (i, token) => default);
                return "not canceled";
            }));

            // Each body waits for the other one.
            public static string Together()
            {
                using var both = new CountdownEvent(2);
                int met = 0;
                Parallel.ForEach(Partitioner.Create(new[] { 1, 2 }, true), new ParallelOptions { MaxDegreeOfParallelism = 2 }, _ => { both.Signal(); if (both.Wait(1500)) { Interlocked.Increment(ref met); } });
                return (met == 2).ToString();
            }

            public static string TogetherAsync() => Get(async () =>
            {
                int running = 0, most = 0;
                await Parallel.ForEachAsync(new[] { 1, 2 }, new ParallelOptions { MaxDegreeOfParallelism = 2 }, async (i, token) =>
                {
                    most = Math.Max(most, Interlocked.Increment(ref running));
                    await Task.Delay(100, token);
                    Interlocked.Decrement(ref running);
                });
                return most.ToString();
            });
        }
        """;

    private static readonly Lazy<CSharpMutationResult> s_mutated = new(() => TestCompiler.Mutate(
        TestCompiler.Compile(Source, preprocessorSymbols: ["NETCOREAPP", "NET6_0_OR_GREATER"]),
        new CSharpMutationOptions { Filter = new MutationFilter { IncludeMutators = ["parallel.*"] } }));

    [Theory]
    [InlineData("async.whenall-to-whenany", "AllResults", "1,2,3", "1,0,0")]
    [InlineData("async.whenall-to-whenany", "AllWaits", "False", "True")]
    [InlineData("async.whenall-to-whenany", "AllFails", "FormatException", "no failure")]
    [InlineData("async.whenall-to-whenany", "AllOfOneFails", "FormatException", "FormatException")]
    [InlineData("async.whenall-to-whenany", "AllOfNone", "0", "0")]
    [InlineData("async.whenany-to-whenall", "AnyOfDone", "1", "2")]
    [InlineData("async.whenany-to-whenall", "AnyFails", "no failure", "FormatException")]
    [InlineData("async.whenany-to-whenall", "AnyIsEarly", "False", "True")]
    [InlineData("parallel.first-item-only", "Loop", "3", "1")]
    [InlineData("parallel.first-item-only", "LoopAsync", "5", "1")]
    [InlineData("parallel.first-item-only", "LoopStream", "4", "1")]
    [InlineData("parallel.ignore-failures", "LoopAsync", "5", "5")]
    [InlineData("parallel.ignore-failures", "LoopFails", "FormatException", "no failure")]
    [InlineData("parallel.ignore-failures", "LoopIsCanceled", "TaskCanceledException", "TaskCanceledException")]
    [InlineData("parallel.one-at-a-time", "LoopAsync", "5", "5")]
    [InlineData("parallel.one-at-a-time", "LoopStream", "4", "4")]
    [InlineData("parallel.one-at-a-time", "LoopIsCanceled", "TaskCanceledException", "TaskCanceledException")]
    [InlineData("parallel.one-at-a-time", "Together", "True", "False")]
    [InlineData("parallel.one-at-a-time", "TogetherAsync", "2", "1")]
    public void The_mutant_does_the_same_on_every_run(string mutator, string method, string original, string mutated)
    {
        CSharpMutationResult result = s_mutated.Value;
        Assert.Empty(result.UnresolvedErrors);
        Assert.DoesNotContain(result.Mutants, m => m.Status == MutantStatus.CompileError && (m.MutatorId.StartsWith("async.", StringComparison.Ordinal) || m.MutatorId.StartsWith("parallel.", StringComparison.Ordinal)));
        using MutatedAssembly assembly = TestCompiler.Load(result);

        string[] lines = Source.ReplaceLineEndings("\n").Split('\n');
        int start = Array.FindIndex(lines, l => l.Contains($"public static string {method}()", StringComparison.Ordinal)) + 1;
        Mutant mutant = result.Mutants.First(m => m.MutatorId == mutator && m.Location.StartLine >= start);
        Assert.Equal(mutator == "async.whenall-to-whenany", mutant.NeedsFreshHost);

        for (int run = 0; run < 5; run++)
        {
            Assert.Equal(original, assembly.Call(0, "Sample.Work", method));
            Assert.Equal(mutated, assembly.Call(mutant.Id, "Sample.Work", method));
        }
    }

    [Fact]
    public void Every_form_of_WhenAll_and_WhenAny() => MutantList.Check(
        """
        using System;
        using System.Collections.Generic;
        using System.Linq;
        using System.Threading.Tasks;
        using static System.Threading.Tasks.Task;
        public static class C
        {
            public static async Task<object?> M(Task a, Task<int> b, Task<int>[] c, List<Task> d, IEnumerable<Task<int>> e, Other other)
            {
                await Task.WhenAll(a, b);
                int[] r = await Task.WhenAll(b, b).ConfigureAwait(false);
                var anonymous = await Task.WhenAll(c.Select(async t => new { Value = await t }));
                await WhenAll(d);
                await Task.WhenAll<int>(e);
                await Task.WhenAll([b, b]);
                Task w = Task.WhenAny(a, b);
                Task<int> f = await Task.WhenAny(c);
                Task g = await Task.WhenAny(d);
                Task<int> h = await Task.WhenAny<int>(b, b);
                Task<int> i = await Task.WhenAny(e);
                await Task.WhenAll(tasks: d);
                other.WhenAll(d);
                return (r, anonymous, w, f, g, h, i);
            }

            public static Task Span(ReadOnlySpan<Task> tasks) => Task.WhenAll(tasks);
        }
        public sealed class Other { public void WhenAll(List<Task> tasks) { } }
        """,
        ["async.when"],
        [],
        """
        async.whenall-to-whenany: Task.WhenAll(a, b) => Task.WhenAny(a, b)
        async.whenall-to-whenany: Task.WhenAll(b, b) => Task.WhenAny(b, b)
        async.whenall-to-whenany: Task.WhenAll(c.Select(async t => new { Value = await t })) => Task.WhenAny(c.Select(async t => new { Value = await t }))
        async.whenall-to-whenany: WhenAll(d) => WhenAny(d)
        async.whenall-to-whenany: Task.WhenAll<int>(e) => Task.WhenAny<int>(e)
        async.whenall-to-whenany: Task.WhenAll([b, b]) => Task.WhenAny([b, b])
        async.whenany-to-whenall: Task.WhenAny(a, b) => Task.WhenAll(a, b)
        async.whenany-to-whenall: Task.WhenAny(c) => Task.WhenAll(c)
        async.whenany-to-whenall: Task.WhenAny(d) => Task.WhenAll(d)
        async.whenany-to-whenall: Task.WhenAny<int>(b, b) => Task.WhenAll<int>(b, b)
        async.whenany-to-whenall: Task.WhenAny(e) => Task.WhenAll(e)
        """);

    [Fact]
    public void Every_form_of_a_parallel_loop() => MutantList.Check(
        """
        using System.Collections.Concurrent;
        using System.Collections.Generic;
        using System.Threading;
        using System.Threading.Tasks;
        public static class C
        {
            public static async Task<bool> M(List<int> a, ParallelOptions o, CancellationToken t, Partitioner<int> p, Dictionary<string, int> d)
            {
                Parallel.ForEach(a, i => { });
                Parallel.ForEach(a, o, (i, state) => state.Stop());
                Parallel.ForEach(a, () => 0, (i, state, sum) => sum + i, sum => { });
                Parallel.ForEach(p, i => { });
                Parallel.ForEach<KeyValuePair<string, int>>(d, i => { });
                Parallel.ForEach(source: a, body: i => { });
                Parallel.ForEach(a, body: i => { });
                await Parallel.ForEachAsync(a, new ParallelOptions { MaxDegreeOfParallelism = 4 }, (i, token) => default);
                await Parallel.ForEachAsync(a, t, (i, token) => default);
                return Parallel.ForEach(a, i => { }).IsCompleted;
            }
        }
        """,
        ["parallel."],
        ["parallel.*"],
        """
        parallel.first-item-only: Parallel.ForEach(a, i => { }) => Parallel.ForEach(a.Take(1), i => { })
        parallel.one-at-a-time: Parallel.ForEach(a, i => { }) => Parallel.ForEach(a, new ParallelOptions { MaxDegreeOfParallelism = 1 }, i => { })
        parallel.first-item-only: Parallel.ForEach(a, o, (i, state) => state.Stop()) => Parallel.ForEach(a.Take(1), o, (i, state) => state.Stop())
        parallel.one-at-a-time: Parallel.ForEach(a, o, (i, state) => state.Stop()) => Parallel.ForEach(a, new ParallelOptions { MaxDegreeOfParallelism = 1 }, (i, state) => state.Stop())
        parallel.first-item-only: Parallel.ForEach(a, () => 0, (i, state, sum) => sum + i, sum => { }) => Parallel.ForEach(a.Take(1), () => 0, (i, state, sum) => sum + i, sum => { })
        parallel.one-at-a-time: Parallel.ForEach(a, () => 0, (i, state, sum) => sum + i, sum => { }) => Parallel.ForEach(a, new ParallelOptions { MaxDegreeOfParallelism = 1 }, () => 0, (i, state, sum) => sum + i, sum => { })
        parallel.one-at-a-time: Parallel.ForEach(p, i => { }) => Parallel.ForEach(p, new ParallelOptions { MaxDegreeOfParallelism = 1 }, i => { })
        parallel.first-item-only: Parallel.ForEach<KeyValuePair<string, int>>(d, i => { }) => Parallel.ForEach<KeyValuePair<string, int>>(d.Take(1), i => { })
        parallel.one-at-a-time: Parallel.ForEach<KeyValuePair<string, int>>(d, i => { }) => Parallel.ForEach<KeyValuePair<string, int>>(d, new ParallelOptions { MaxDegreeOfParallelism = 1 }, i => { })
        parallel.first-item-only: Parallel.ForEachAsync(a, new ParallelOptions { MaxDegreeOfParallelism = 4 }, (i, token) => default) => Parallel.ForEachAsync(a.Take(1), new ParallelOptions { MaxDegreeOfParallelism = 4 }, (i, token) => default)
        parallel.one-at-a-time: Parallel.ForEachAsync(a, new ParallelOptions { MaxDegreeOfParallelism = 4 }, (i, token) => default) => Parallel.ForEachAsync(a, new ParallelOptions { MaxDegreeOfParallelism = 1 }, (i, token) => default)
        parallel.ignore-failures: Parallel.ForEachAsync(a, new ParallelOptions { MaxDegreeOfParallelism = 4 }, (i, token) => default) => Parallel.ForEachAsync(a, new ParallelOptions { MaxDegreeOfParallelism = 4 }, (i, token) => default) /* exceptions ignored */
        parallel.first-item-only: Parallel.ForEachAsync(a, t, (i, token) => default) => Parallel.ForEachAsync(a.Take(1), t, (i, token) => default)
        parallel.one-at-a-time: Parallel.ForEachAsync(a, t, (i, token) => default) => Parallel.ForEachAsync(a, new ParallelOptions { MaxDegreeOfParallelism = 1 }, (i, token) => default)
        parallel.ignore-failures: Parallel.ForEachAsync(a, t, (i, token) => default) => Parallel.ForEachAsync(a, t, (i, token) => default) /* exceptions ignored */
        parallel.first-item-only: Parallel.ForEach(a, i => { }) => Parallel.ForEach(a.Take(1), i => { })
        parallel.one-at-a-time: Parallel.ForEach(a, i => { }) => Parallel.ForEach(a, new ParallelOptions { MaxDegreeOfParallelism = 1 }, i => { })
        """);

    [Fact]
    public void A_loop_over_an_asynchronous_sequence()
    {
        const string source = """
            using System.Collections.Generic;
            using System.Threading.Tasks;
            public static class C { public static Task M(IAsyncEnumerable<int> n) => Parallel.ForEachAsync(n, (i, token) => default); }
            """;

        CSharpMutationResult result = TestCompiler.Mutate(
            TestCompiler.Compile(source, preprocessorSymbols: ["NETCOREAPP", "NET6_0_OR_GREATER"]), new CSharpMutationOptions { Filter = new MutationFilter { IncludeMutators = ["parallel.*"] } });

        Assert.Multiple(
            () => result.UnresolvedErrors.ShouldBeEmpty(),
            () => result.Mutants.Select(m => (m.MutatorId, m.Status)).ShouldBe(
                [("parallel.first-item-only", MutantStatus.Pending), ("parallel.one-at-a-time", MutantStatus.Pending), ("parallel.ignore-failures", MutantStatus.Pending)]));
    }
}
