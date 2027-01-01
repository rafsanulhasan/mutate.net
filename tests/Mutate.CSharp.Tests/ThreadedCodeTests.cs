using MutateNet.Core;

namespace MutateNet.CSharp.Tests;

/// <summary>Mutants in members that work with locks, atomic operations, shared collections or threads are flagged for a look with pauses.</summary>
public sealed class ThreadedCodeTests
{
    private static void Check(string member, bool threads, string more = "")
    {
        CSharpMutationResult result = TestCompiler.Mutate($$"""
            using System;
            using System.Collections.Concurrent;
            using System.Collections.Generic;
            using System.Threading;
            using System.Threading.Tasks;

            public class C
            {
                private readonly object _gate = new object();
                private readonly ConcurrentDictionary<int, int> _seen = new ConcurrentDictionary<int, int>();
                private readonly List<int> _list = new List<int>();
                private volatile bool _done;
                private int _count;
                private SemaphoreSlim Turn { get; } = new SemaphoreSlim(1);

                {{member}}

                public int Other(int a) => a * 7;
            }
            {{more}}
            """);

        Mutant[] found = [.. result.Mutants.Where(m => m.OriginalText == "a + 1")];
        Assert.Multiple(
            () => found.ShouldNotBeEmpty(),
            () => found.ShouldAllBe(m => m.UsesThreads == threads),
            () => result.Mutants.Where(m => m.OriginalText == "a * 7").ShouldAllBe(m => !m.UsesThreads));
    }

    [Theory]
    [InlineData("lock (_gate) { _count = 2; } return a + 1;", true)]
    [InlineData("Interlocked.Increment(ref _count); return a + 1;", true)]
    [InlineData("System.Threading.Volatile.Write(ref _count, 1); return a + 1;", true)]
    [InlineData("_seen[1] = 2; return a + 1;", true)]
    [InlineData("this._done = true; return a + 1;", true)]
    [InlineData("Turn.Wait(); return a + 1;", true)]
    [InlineData("new Thread(() => _count = 1).Start(); return a + 1;", true)]
    [InlineData("Parallel.For(0, 2, i => { }); return a + 1;", true)]
    [InlineData("var own = new ConcurrentQueue<int>(); return a + 1;", true)]
    [InlineData("Func<int> later = () => { lock (_gate) { return 2; } }; return a + 1;", true)]
    [InlineData("_list.Add(a); _count = 2; return a + 1;", false)]
    [InlineData("Task.Delay(1).Wait(); return a + 1;", false)]
    public void A_method_counts_by_the_names_in_it(string body, bool threads) => Check($"public int M(int a) {{ {body} }}", threads);

    [Fact]
    public void Nothing_counts_in_a_file_without_such_names()
    {
        CSharpMutationResult result = TestCompiler.Mutate("public class C { public int M(int a) => a + 1; }");

        Assert.Multiple(() => result.Mutants.ShouldNotBeEmpty(), () => result.Mutants.ShouldAllBe(m => !m.UsesThreads));
    }

    [Fact]
    public void A_primary_constructor_parameter_is_known_by_its_type() =>
        Check(
            "public int P(int a) => a * 7;",
            threads: true,
            "public class D(SemaphoreSlim turn, int size) { public int M(int a) { turn.Wait(); return a + 1; } public int N(int a) => size * a; }");

    [Theory]
    [InlineData("ConcurrentDictionary", true)]
    [InlineData("Lock", true)]
    [InlineData("lock", false)]
    [InlineData("Task", false)]
    [InlineData("", false)]
    public void The_names_are_those_of_types(string name, bool threads) => ThreadingNames.Contains(name).ShouldBe(threads);
}
